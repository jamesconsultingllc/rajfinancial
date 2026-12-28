using System.Diagnostics;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Middleware.RateLimit;

/// <summary>
///     Per-endpoint rate-limit gate. Resolves a <see cref="RateLimitResolution" /> via
///     <see cref="IRateLimitPolicyResolver" />; if a policy applies, hashes the
///     authenticated user id and consults <see cref="IRateLimitStore" />. Throws
///     <see cref="RateLimitedException" /> on rejection so <see cref="ExceptionMiddleware" />
///     produces the canonical <c>429</c> / <c>503</c> + <c>Retry-After</c> response.
/// </summary>
/// <remarks>
///     <para>
///         The resolved <see cref="RateLimitResolution.Tier" /> is attached to every metric
///         and activity emission. The middleware does NOT re-read
///         <see cref="FunctionContext.Items" /> for the tier — the resolver is the single
///         source of truth, including the "missing → Premium" most-permissive fallback.
///     </para>
///     <para>
///         <strong>Tier-change mid-window:</strong> counters in the distributed store are
///         keyed by <c>(userIdHash, window)</c> only — see
///         <see cref="Storage.RateLimitCounterEntity" />. A user whose tier changes mid-window
///         continues to share the existing counter; the new tier's numeric limits are applied
///         to that shared count on the next request. This is intentional — keying counters by
///         tier would let a user spend their old-tier quota and then immediately spend a
///         fresh new-tier quota in the same minute, which is abuse-amplifying.
///     </para>
/// </remarks>
public partial class RateLimitMiddleware(
    IRateLimitPolicyResolver policyResolver,
    IRateLimitStore store,
    ILogger<RateLimitMiddleware> logger)
    : IFunctionsWorkerMiddleware
{
    private const string StoreUnhandledFailureReason = "unhandled_exception";
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var resolution = policyResolver.Resolve(context);
        var policy = resolution.Policy;
        var tier = resolution.Tier;

        if (policy.IsNoOp)
        {
            await next(context);
            return;
        }

        if (!context.Items.TryGetValue(FunctionContextKeys.UserId, out var userIdObj) ||
            userIdObj is not string userId ||
            string.IsNullOrWhiteSpace(userId))
        {
            LogMissingUserId(context.FunctionDefinition.Name, policy.Kind);
            await next(context);
            return;
        }

        using var activity = RateLimitTelemetry.StartActivity(RateLimitTelemetry.ActivityCheck);
        activity?.SetTag(RateLimitTelemetry.PolicyKindTag, policy.Kind.ToString());
        activity?.SetTag(RateLimitTelemetry.CodeFunctionTag, context.FunctionDefinition.Name);
        activity?.SetTag(RateLimitTelemetry.SubscriptionTierTag, RateLimitTelemetry.TierTagValue(tier));

        var userIdHash = UserIdHashing.Hash(userId);
        var decision = await ConsumeAsync(context, userIdHash, policy, activity);

        activity?.SetTag(RateLimitTelemetry.OutcomeTag, ResolveOutcomeTag(decision));

        if (decision.Allowed)
        {
            RateLimitTelemetry.RecordAllowed(policy.Kind, decision.StoreUnavailable, tier);
            if (decision.StoreUnavailable)
                LogFailedOpen(context.FunctionDefinition.Name, userIdHash);
            await next(context);
            return;
        }

        RateLimitTelemetry.RecordRejected(policy.Kind, decision.Window, policy.FailureMode, decision.StoreUnavailable, tier);
        activity?.SetTag(RateLimitTelemetry.WindowTag, decision.Window.ToString());

        var retryAfterSeconds = RateLimitResponseHelper.RetryAfterSeconds(decision.RetryAfter);
        if (decision.StoreUnavailable)
            LogFailedClosed(context.FunctionDefinition.Name, userIdHash, retryAfterSeconds);
        else
            LogRejected(context.FunctionDefinition.Name, userIdHash, decision.Window, retryAfterSeconds);

        throw new RateLimitedException(decision.RetryAfter, decision.StoreUnavailable, decision.Window);
    }

    /// <summary>
    ///     Outcome tag used on the activity and metric — must match the tag emitted
    ///     by <see cref="RateLimitTelemetry.RecordRejected" /> so traces and metrics
    ///     agree (<c>store_error</c> takes precedence over <c>allowed</c>/<c>rejected</c>).
    /// </summary>
    private static string ResolveOutcomeTag(RateLimitDecision decision)
    {
        if (decision.StoreUnavailable)
            return RateLimitTelemetry.OutcomeStoreError;
        return decision.Allowed
            ? RateLimitTelemetry.OutcomeAllowed
            : RateLimitTelemetry.OutcomeRejected;
    }

    private async Task<RateLimitDecision> ConsumeAsync(
        FunctionContext context,
        string userIdHash,
        RateLimitPolicy policy,
        Activity? activity)
    {
        try
        {
            return await store.TryConsumeAsync(userIdHash, policy, context.CancellationToken);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // The invocation itself was cancelled. Any other cancellation (a store client
            // timeout) is a store failure and goes through the failure mode below.
            throw;
        }
        catch (System.Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, StoreUnhandledFailureReason);
            activity?.SetTag(RateLimitTelemetry.ErrorTypeTag, ex.GetType().Name);
            RateLimitTelemetry.RecordStoreError(StoreUnhandledFailureReason);
            LogStoreUnhandled(ex, context.FunctionDefinition.Name, policy.FailureMode);
            return policy.FailureMode == RateLimitFailureMode.FailClosed
                ? RateLimitDecision.RejectFailClosed(TimeSpan.FromSeconds(60))
                : RateLimitDecision.AllowFailOpen();
        }
    }
}
