using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// <see cref="AIFunction"/> decorator for every <see cref="AiToolKind.Confirm"/>
/// tool. Routes the model's confirm-tool invocation through
/// <see cref="IConfirmationTokenStore.ClaimAsync"/>, dispatches on the 8
/// <see cref="ConfirmTokenClaimKind"/> outcomes with anti-enumeration
/// semantics (B2 AC4/AC5 — AB#669), re-checks entity ownership at confirm
/// time, and rolls back via
/// <see cref="IConfirmationTokenStore.AbandonAsync"/> when the inner write
/// throws.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a sibling decorator to <c>SafetyAIFunction</c>:</b>
/// <c>SafetyAIFunction</c> invokes the inner tool BEFORE any safety
/// invariant runs, then issues the confirmation token on the way out
/// — exactly what AC4/AC5 forbid for Confirm tools. It also reads
/// <see cref="AiSafetyClaimTypes.EntityIdArgument"/> from
/// <see cref="AIFunctionArguments"/>, which Confirm tools never carry
/// (the entity-id is bound at issue time on
/// <see cref="ConfirmationTokenEntry.EntityId"/>). The registry composes
/// <c>SafetyAIFunction</c> for non-Confirm tools and this class for
/// Confirm tools; both are wrapped by the outermost <c>TelemetryAIFunction</c>.
/// </para>
/// <para>
/// <b>Schema augmentation:</b> the model needs the inner tool's
/// domain-specific args PLUS two security args (
/// <see cref="AiConfirmArgumentNames.ConfirmationToken"/>,
/// <see cref="AiConfirmArgumentNames.PayloadHash"/>) injected as required
/// properties. <see cref="JsonSchema"/> overrides the inner's schema to
/// emit the unified shape; inner's invocation receives the full args dict
/// and silently ignores the two security keys.
/// </para>
/// <para>
/// <b>Anti-enumeration policy:</b>
/// <see cref="ConfirmTokenClaimKind.NotFound"/>,
/// <see cref="ConfirmTokenClaimKind.CallerMismatch"/>, and
/// <see cref="ConfirmTokenClaimKind.HashMismatch"/> all surface with the
/// IDENTICAL exception type, error code
/// (<see cref="AiSafetyErrorCodes.WriteRequiresPreview"/>), and message
/// text. Only the activity tag
/// <see cref="AiSafetyTelemetry.TagConfirmOutcome"/> and operational logs
/// distinguish them, so an attacker probing tokens cannot derive
/// "exists-vs-doesn't-exist" through error codes.
/// </para>
/// <para>
/// <b>Inner-exception rollback:</b> on <see cref="ConfirmTokenClaimKind.Granted"/>
/// the entry transitions to <see cref="ConfirmationTokenState.InFlight"/>.
/// If the inner write throws, we call
/// <see cref="IConfirmationTokenStore.AbandonAsync"/> on a best-effort
/// basis so the entry reverts to <see cref="ConfirmationTokenState.Issued"/>
/// and a retry is possible. <see cref="OperationCanceledException"/> is
/// excluded — the InFlight row times out naturally via cleanup.
/// </para>
/// </remarks>
internal sealed partial class AiConfirmFunction : AIFunction
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AIFunction _inner;
    private readonly AiToolDescriptor _descriptor;
    private readonly IConfirmationTokenStore _store;
    private readonly ILogger<AiConfirmFunction> _logger;
    private readonly Lazy<JsonElement> _augmentedSchema;

    internal AiConfirmFunction(
        AIFunction inner,
        AiToolDescriptor descriptor,
        IConfirmationTokenStore store,
        ILogger<AiConfirmFunction> logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        if (descriptor.Kind != AiToolKind.Confirm)
        {
            throw new InvalidOperationException(
                $"AiConfirmFunction can only wrap Kind=Confirm tools; got Kind={descriptor.Kind} " +
                $"for tool '{descriptor.Name}' (scope='{descriptor.Scope}').");
        }

        _inner = inner;
        _descriptor = descriptor;
        _store = store;
        _logger = logger;
        // Build once, lazily — JsonSchema is queried per-request by the SDK.
        _augmentedSchema = new Lazy<JsonElement>(() => ConfirmToolSchemaAugmenter.Augment(inner.JsonSchema));
    }

    internal AIFunction Inner => _inner;
    internal AiToolDescriptor Descriptor => _descriptor;

    public override string Name => _inner.Name;
    public override string Description => _inner.Description;

    /// <summary>
    /// Returns the inner tool's JSON schema patched to require the two
    /// security args. The augmented schema is the only schema the model
    /// ever sees for this tool.
    /// </summary>
    public override JsonElement JsonSchema => _augmentedSchema.Value;

    public override JsonElement? ReturnJsonSchema => _inner.ReturnJsonSchema;
    public override JsonSerializerOptions JsonSerializerOptions => _inner.JsonSerializerOptions;
    public override MethodInfo? UnderlyingMethod => _inner.UnderlyingMethod;
    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _inner.AdditionalProperties;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        using var activity = AiSafetyTelemetry.ActivitySource.StartActivity(AiSafetyTelemetry.SpanConsumeToken);
        activity?.SetTag(AiSafetyTelemetry.TagToolName, _inner.Name);
        activity?.SetTag(AiSafetyTelemetry.TagToolScope, _descriptor.Scope);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmInnerInvoked, false);

        var ctx = AiSafetyArgumentReader.ResolveRequestContext(arguments, _inner.Name, _descriptor.Scope);

        var token = AiSafetyArgumentReader.ReadStringArgument(arguments, AiConfirmArgumentNames.ConfirmationToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            return RejectMissingArgument(activity, AiConfirmArgumentNames.ConfirmationToken);
        }

        var payloadHash = AiSafetyArgumentReader.ReadStringArgument(arguments, AiConfirmArgumentNames.PayloadHash);
        if (string.IsNullOrWhiteSpace(payloadHash))
        {
            return RejectMissingArgument(activity, AiConfirmArgumentNames.PayloadHash);
        }

        var result = await _store.ClaimAsync(token, ctx.CallerSubjectHash, payloadHash, cancellationToken).ConfigureAwait(false);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, result.Outcome.ToString());

        return result.Outcome switch
        {
            ConfirmTokenClaimKind.Granted =>
                await HandleGrantedAsync(arguments, ctx, token, result.Entry!, activity, cancellationToken).ConfigureAwait(false),
            ConfirmTokenClaimKind.AlreadyCompleted =>
                HandleAlreadyCompleted(ctx, result.Entry!, activity),
            ConfirmTokenClaimKind.Expired =>
                ThrowExpired(ctx),
            ConfirmTokenClaimKind.InFlight =>
                ThrowInFlight(ctx),
            ConfirmTokenClaimKind.ExecutionIncomplete =>
                ThrowExecutionIncomplete(),
            ConfirmTokenClaimKind.NotFound =>
                ThrowAntiEnum(result.Outcome, ctx, payloadHash),
            ConfirmTokenClaimKind.CallerMismatch =>
                ThrowAntiEnum(result.Outcome, ctx, payloadHash),
            ConfirmTokenClaimKind.HashMismatch =>
                ThrowAntiEnum(result.Outcome, ctx, payloadHash),
            _ => throw new InvalidOperationException(
                $"AiConfirmFunction received unknown ConfirmTokenClaimKind '{result.Outcome}' " +
                $"for tool '{_inner.Name}'. The store must be updated to handle this outcome explicitly."),
        };
    }

    private async ValueTask<object?> HandleGrantedAsync(
        AIFunctionArguments arguments,
        AiRequestContext ctx,
        string token,
        ConfirmationTokenEntry entry,
        Activity? activity,
        CancellationToken ct)
    {
        EnsureEntityOwnership(ctx, entry);

        activity?.SetTag(AiSafetyTelemetry.TagConfirmInnerInvoked, true);
        LogGranted(_inner.Name, _descriptor.Scope, ctx.CallerSubjectHash);

        object? innerResult;
        try
        {
            innerResult = await _inner.InvokeAsync(arguments, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Don't abandon on cancellation — the InFlight row times out naturally
            // via the weekly cleanup sweep. Calling AbandonAsync here would race
            // against the cleanup or against a deliberate retry by the caller.
            throw;
        }
        catch (Exception ex)
        {
            try
            {
                // Use CancellationToken.None for the rollback so a client-aborted
                // or timed-out request still gets a best-effort Abandon (otherwise
                // the row sits InFlight until TTL cleanup, forcing the next claim
                // to surface ConfirmInFlight). The original cancellation has
                // already taken effect on the inner tool invocation above.
                await _store.AbandonAsync(token, ctx.CallerSubjectHash, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception abandonEx)
            {
                LogAbandonFailed(abandonEx, _inner.Name, abandonEx.GetType().FullName ?? "unknown");
            }
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().FullName);
            throw;
        }

        var resultJson = JsonSerializer.Serialize(innerResult, JsonOptions);
        try
        {
            // Use CancellationToken.None for completion persistence: the inner
            // write already succeeded, so the durable Completed transition is
            // critical for idempotent replay. A client-aborted or timed-out
            // request that cancels here would leave the row InFlight forever
            // (TTL cleanup eventually clears it, but every replay in between
            // surfaces ConfirmInFlight/ExecutionIncomplete to the user even
            // though the write actually applied).
            await _store.CompleteAsync(token, ctx.CallerSubjectHash, resultJson, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception completeEx)
        {
            // Operator-visible: the write applied but we couldn't durably
            // record completion. Cleanup sweep will eventually clear the
            // InFlight row via TTL; until then replays surface InFlight or
            // ExecutionIncomplete. Returning the inner result still gives
            // the caller a useful response for this invocation.
            LogCompleteFailed(completeEx, _inner.Name, completeEx.GetType().FullName ?? "unknown");
        }
        return innerResult;
    }

    private object? HandleAlreadyCompleted(AiRequestContext ctx, ConfirmationTokenEntry entry, Activity? activity)
    {
        EnsureEntityOwnership(ctx, entry);

        LogAlreadyCompleted(_inner.Name);
        AiSafetyTelemetry.TokenIdempotentHit.Add(1, BuildToolTags());

        // Returning the cached payload as a JsonElement keeps the asymmetry vs
        // Granted explicit: Granted returns the inner tool's typed value;
        // AlreadyCompleted returns the deserialized JSON snapshot. Callers that
        // need a typed value must re-deserialize; in practice the FunctionInvoker
        // serializes either shape back to the model identically.
        var json = entry.ResultPayloadJson ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Re-verifies the principal still owns the entity bound to this token
    /// (entity-claim re-check at confirm time). When the entry has no bound
    /// entity, this is a no-op. On a check failure, the cached payload (if
    /// any) is NEVER returned — serving it would leak data whose
    /// authorization changed between preview and confirm.
    /// </summary>
    private void EnsureEntityOwnership(AiRequestContext ctx, ConfirmationTokenEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.EntityId))
        {
            return;
        }

        if (EntityClaimMatcher.PrincipalHasMatchingEntityClaim(ctx.Principal, entry.EntityId))
        {
            return;
        }

        const string reason = "entity_revoked_post_issue";
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantEntityScope },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, reason },
        };
        AiSafetyTelemetry.EntityScopeBlocked.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        LogEntityRecheckFailed(_inner.Name, entry.EntityId, reason);

        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.EntityScopeViolation,
            $"Tool '{_inner.Name}' rejected: caller no longer owns the entity bound to this confirmation token.");
    }

    private object? RejectMissingArgument(Activity? activity, string argName)
    {
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantPreviewConfirm },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, "missing_" + argName },
        };
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, "MissingArgument");
        LogMissingArgument(_inner.Name, argName);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.WriteRequiresPreview,
            AntiEnumMessage(_inner.Name));
    }

    private object? ThrowAntiEnum(ConfirmTokenClaimKind outcome, AiRequestContext ctx, string presentedHash)
    {
        var tags = BuildAntiEnumTags();
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        LogClaimRejected(outcome.ToString(), _inner.Name, ctx.CallerSubjectHash, presentedHash);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.WriteRequiresPreview,
            AntiEnumMessage(_inner.Name));
    }

    private object? ThrowExpired(AiRequestContext ctx)
    {
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantPreviewConfirm },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, "token_expired" },
        };
        AiSafetyTelemetry.TokenExpired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        LogExpired(_inner.Name, ctx.CallerSubjectHash);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.ConfirmTokenExpired,
            $"Confirmation token for tool '{_inner.Name}' has expired. Request a fresh preview.");
    }

    private object? ThrowInFlight(AiRequestContext ctx)
    {
        LogInFlight(_inner.Name, ctx.CallerSubjectHash);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.ConfirmInFlight,
            $"Confirmation token for tool '{_inner.Name}' is currently in-flight by another execution. Retry shortly.");
    }

    private object? ThrowExecutionIncomplete()
    {
        LogExecutionIncomplete(_inner.Name);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.ConfirmExecutionIncomplete,
            $"A previous attempt to execute tool '{_inner.Name}' with this confirmation token did not complete. " +
            "The write's outcome is unknown; request a fresh preview rather than retrying.");
    }

    private static string AntiEnumMessage(string toolName) =>
        $"Tool '{toolName}' requires a prior preview. Issue a write-preview call first and pass its confirmation_token and payload_hash.";

    private TagList BuildToolTags() => new()
    {
        { AiSafetyTelemetry.TagToolName, _inner.Name },
        { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
    };

    private TagList BuildAntiEnumTags() => new()
    {
        { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantPreviewConfirm },
        { AiSafetyTelemetry.TagToolName, _inner.Name },
        { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
        { AiSafetyTelemetry.TagErrorType, "preview_required" },
    };
}
