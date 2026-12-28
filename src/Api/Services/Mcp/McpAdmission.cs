using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Who may call and how often: the token policy, then the rate limit of this user and client.
///     Both fail closed.
/// </summary>
internal sealed partial class McpAdmission(
    McpOptions options,
    McpTokenValidator tokens,
    IRateLimitStore rateLimits,
    McpRefusalLog refusals,
    ILogger<McpAdmission> logger)
{
    private const string STORE_FAILURE_REASON = "unhandled_exception";
    private static readonly TimeSpan StoreRetryAfter = TimeSpan.FromSeconds(60);

    /// <summary>The caller, or <c>null</c> when the refusal has been written to the response.</summary>
    public async Task<McpCaller?> AdmitAsync(HttpContext context)
    {
        var caller = await AuthenticateAsync(context);
        return caller is not null && await WithinRateLimitAsync(context, caller) ? caller : null;
    }

    private async Task<McpCaller?> AuthenticateAsync(HttpContext context)
    {
        var header = context.Request.Headers.Authorization;
        var value = header.Count == 1 ? header[0] : null;
        if (value is null || !value.StartsWith(HttpHeaderNames.BearerSchemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            refusals.RecordAnonymous(McpRefusalReason.NoToken);
            Challenge(context.Response, StatusCodes.Status401Unauthorized, error: null);
            return null;
        }

        var (outcome, caller) = await tokens.ValidateAsync(
            value[HttpHeaderNames.BearerSchemePrefix.Length..].Trim(), context.RequestAborted);
        switch (outcome)
        {
            case McpTokenOutcome.Accepted:
                return caller;
            case McpTokenOutcome.InsufficientScope:
                Challenge(context.Response, StatusCodes.Status403Forbidden, "insufficient_scope");
                break;
            case McpTokenOutcome.UnknownClient:
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                break;
            case McpTokenOutcome.Unavailable:
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                break;
            default:
                Challenge(context.Response, StatusCodes.Status401Unauthorized, "invalid_token");
                break;
        }

        return null;
    }

    private void Challenge(HttpResponse response, int status, string? error)
    {
        response.StatusCode = status;
        var errorPart = error is null ? string.Empty : $"error=\"{error}\", ";
        response.Headers.WWWAuthenticate =
            $"Bearer {errorPart}resource_metadata=\"{options.MetadataUrl}\", scope=\"{options.RequestedScope}\"";
    }

    private async Task<bool> WithinRateLimitAsync(HttpContext context, McpCaller caller)
    {
        var key = UserIdHashing.Hash($"{caller.ObjectId}|{caller.ClientId}");
        var policy = new RateLimitPolicy(
            RateLimitPolicyKind.McpToolCalling, options.RequestsPerMinute, options.RequestsPerHour,
            RateLimitFailureMode.FailClosed);

        RateLimitDecision decision;
        try
        {
            decision = await rateLimits.TryConsumeAsync(key, policy, context.RequestAborted);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            LogRateLimitStoreFailed(ex.GetType().Name);
            RateLimitTelemetry.RecordStoreError(STORE_FAILURE_REASON);
            decision = RateLimitDecision.RejectFailClosed(StoreRetryAfter);
        }

        // The tier is not looked up for an MCP call; the counters say so.
        if (decision.Allowed)
        {
            RateLimitTelemetry.RecordAllowed(policy.Kind, decision.StoreUnavailable, tier: null);
            return true;
        }

        RateLimitTelemetry.RecordRejected(
            policy.Kind, decision.Window, policy.FailureMode, decision.StoreUnavailable, tier: null);
        refusals.Record(
            decision.StoreUnavailable ? McpRefusalReason.RateLimitUnavailable : McpRefusalReason.RateLimited,
            caller);

        context.Response.StatusCode = decision.StoreUnavailable
            ? StatusCodes.Status503ServiceUnavailable
            : StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = Math.Max((int)Math.Ceiling(decision.RetryAfter.TotalSeconds), 1)
            .ToString(CultureInfo.InvariantCulture);
        return false;
    }

    [LoggerMessage(EventId = 5603, Level = LogLevel.Error,
        Message = "MCP rate-limit store failed ({ErrorType}); the call was refused")]
    private partial void LogRateLimitStoreFailed(string errorType);
}
