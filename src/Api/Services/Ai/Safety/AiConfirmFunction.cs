using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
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
    private const string CALLER_OWNED_REJECTED_OUTCOME = "CallerOwnedRejected";

    private readonly AIFunction _inner;
    private readonly AiToolDescriptor _descriptor;
    private readonly IConfirmationTokenStore _store;
    private readonly ILogger<AiConfirmFunction> _logger;
    private readonly Lazy<JsonElement> _augmentedSchema;
    // Name of the WritePreview tool this Confirm tool partners with.
    // The registry validates the pairing at construction (each Confirm
    // is referenced by exactly one WritePreview's ConfirmToolName); we
    // re-verify at claim time that the redeemed token was issued for
    // *this* partner, preventing cross-tool replay of a same-caller +
    // same-hash token between unrelated write pairs.
    private readonly string _partnerPreviewToolName;

    internal AiConfirmFunction(
        AIFunction inner,
        AiToolDescriptor descriptor,
        string partnerPreviewToolName,
        IConfirmationTokenStore store,
        ILogger<AiConfirmFunction> logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(partnerPreviewToolName);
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
        _partnerPreviewToolName = partnerPreviewToolName;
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

        if (_descriptor.EntityScope == EntityScopeRequirement.CallerOwned)
        {
            // Reject before ClaimAsync so a caller-owned confirm that names
            // another target (or comes from an unverifiable caller) never
            // moves the token row to InFlight. The post-claim re-check in
            // HasEntityScopeViolation still runs on Granted/AlreadyCompleted.
            EnforceCallerOwnedBeforeClaim(arguments, ctx, activity);
        }

        var token = AiSafetyArgumentReader.ReadStringArgumentStrict(arguments, AiConfirmArgumentNames.ConfirmationToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            return RejectMissingArgument(activity, AiConfirmArgumentNames.ConfirmationToken);
        }

        var payloadHash = AiSafetyArgumentReader.ReadStringArgumentStrict(arguments, AiConfirmArgumentNames.PayloadHash);
        if (string.IsNullOrWhiteSpace(payloadHash))
        {
            return RejectMissingArgument(activity, AiConfirmArgumentNames.PayloadHash);
        }

        // Validate payload_hash format BEFORE calling the store or logging.
        // SHA-256 lowercase hex = 64 chars [0-9a-f]. The issuer produces
        // exactly this shape; an attacker-controlled deviation is funneled
        // through the anti-enum WriteRequiresPreview surface without ever
        // logging the raw value (prevents log flooding / unsafe log content).
        if (!IsValidPayloadHash(payloadHash))
        {
            return RejectMalformedPayloadHash(activity, payloadHash.Length);
        }

        // Server-side payload-binding (AiPreview docs: "the server NEVER
        // trusts the client-supplied hash; it re-canonicalizes the payload
        // presented at confirm time"). Re-derive the canonical hash from the
        // arguments dict (excluding the two security keys) and use the
        // SERVER-COMPUTED value as ClaimAsync's authoritative hash. Without
        // this, a model could send a valid (token, payload_hash) pair while
        // mutating the rest of the args, executing a different write than
        // was previewed. We additionally compare the model-presented hash to
        // the recomputed one (constant time) and surface a mismatch through
        // the anti-enum surface so a tampered hash never reaches the store.
        var computedHash = ConfirmPayloadHashRecomputer.ComputeCanonicalHash(arguments);
        if (!ConfirmPayloadHashRecomputer.FixedTimeHashEquals(payloadHash, computedHash))
        {
            return RejectPayloadHashRecomputeMismatch(activity, payloadHash.Length, computedHash.Length);
        }

        // Round 12 finding: if cancellation triggers during ClaimAsync (e.g.,
        // HTTP request cancel/timeout) AFTER the store has transitioned the
        // row to InFlight but BEFORE we receive the result, propagating the
        // OperationCanceledException would leave the row stuck InFlight until
        // TTL cleanup and break legitimate retries / idempotent replay. We
        // best-effort Abandon (with CancellationToken.None so the abandon
        // itself can't be re-cancelled) before rethrowing. AbandonAsync is a
        // no-op when the row is not in InFlight, so it's safe to call
        // unconditionally — covers both the "cancelled before transition"
        // and "cancelled after transition" races.
        ConfirmTokenClaimResult result;
        try
        {
            result = await _store.ClaimAsync(token, ctx.CallerSubjectHash, computedHash, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await AbandonQuietlyAsync(token, ctx.CallerSubjectHash).ConfigureAwait(false);
            throw;
        }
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
                ThrowAntiEnum(result.Outcome, ctx, computedHash),
            ConfirmTokenClaimKind.CallerMismatch =>
                ThrowAntiEnum(result.Outcome, ctx, computedHash),
            ConfirmTokenClaimKind.HashMismatch =>
                ThrowAntiEnum(result.Outcome, ctx, computedHash),
            _ => throw new InvalidOperationException(
                $"AiConfirmFunction received unknown ConfirmTokenClaimKind '{result.Outcome}' " +
                $"for tool '{_inner.Name}'. The store must be updated to handle this outcome explicitly."),
        };
    }

    /// <summary>
    /// Anti-enumeration rejection for the payload-hash recompute mismatch
    /// path: the model-presented <c>payload_hash</c> arg did not equal the
    /// hash the server re-derived from the canonicalized request arguments
    /// (excluding the two security keys
    /// <see cref="AiConfirmArgumentNames.ConfirmationToken"/> and
    /// <see cref="AiConfirmArgumentNames.PayloadHash"/>). The actual
    /// re-canonicalization lives in
    /// <see cref="ConfirmPayloadHashRecomputer.ComputeCanonicalHash"/>,
    /// which is invoked from <see cref="InvokeCoreAsync"/> before this
    /// method is called; this method only emits the AC8 bypass-attempt
    /// telemetry, the operator log (with hash <em>lengths</em>, never the
    /// hash values themselves), and throws the same anti-enum exception
    /// type/code/message as NotFound / CallerMismatch / HashMismatch so
    /// the four reject paths are indistinguishable at the boundary.
    /// </summary>
    private object? RejectPayloadHashRecomputeMismatch(Activity? activity, int presentedLength, int computedLength)
    {
        var tags = BuildAntiEnumTags();
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, "PayloadHashRecomputeMismatch");
        // NEVER log either hash value — the presented one is attacker-
        // controlled and the computed one fingerprints the user's args
        // (which may carry PII). Lengths are bounded constants and only
        // useful as a sanity check that both inputs reached the comparator.
        LogPayloadHashRecomputeMismatch(_inner.Name, presentedLength, computedLength);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.WriteRequiresPreview,
            AntiEnumMessage(_inner.Name));
    }

    private static bool IsValidPayloadHash(string value)
    {
        // SHA-256 lowercase hex = exactly 64 chars from [0-9a-f]. Shared
        // contract owned by ConfirmPayloadHashRecomputer so the canonicalizer
        // and the boundary validator can never drift apart. Anything else
        // from the boundary is rejected via the anti-enum surface BEFORE
        // touching the store or logging the value verbatim — prevents log
        // flooding / unsafe log content via an attacker-controlled string.
        if (value.Length != ConfirmPayloadHashRecomputer.HashHexLength)
        {
            return false;
        }
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var isDigit = c is >= '0' and <= '9';
            var isLowerHex = c is >= 'a' and <= 'f';
            if (!isDigit && !isLowerHex)
            {
                return false;
            }
        }
        return true;
    }

    private async ValueTask<object?> HandleGrantedAsync(
        AIFunctionArguments arguments,
        AiRequestContext ctx,
        string token,
        ConfirmationTokenEntry entry,
        Activity? activity,
        CancellationToken ct)
    {
        // Tool-binding re-check: ClaimAsync only matches caller + payload-hash,
        // not the tool name the token was issued for. Without this guard, a
        // token issued for write-preview pair (preview.A, confirm.A) could be
        // replayed against confirm.B (same caller + same hash) and reach
        // confirm.B's inner write. On mismatch we MUST await the abandon
        // before throwing — fire-and-forget races against the legitimate
        // confirm on the original pair, which would then surface ConfirmInFlight
        // to a well-formed caller. Pattern mirrors the entity-scope rollback
        // below: predicate -> await abandon -> [DoesNotReturn] throw.
        if (HasToolBindingMismatch(entry, activity))
        {
            await AbandonQuietlyAsync(token, ctx.CallerSubjectHash).ConfigureAwait(false);
            ThrowToolBindingMismatch(entry);
        }

        if (HasEntityScopeViolation(ctx, entry))
        {
            // Same rollback rationale as the cross-tool binding mismatch above:
            // ClaimAsync has already transitioned the row to InFlight, so a
            // post-claim entity-ownership failure must best-effort Abandon
            // (CancellationToken.None) — otherwise the row sits InFlight
            // until TTL cleanup and subsequent retries surface ConfirmInFlight
            // / ExecutionIncomplete instead of the real authorization failure.
            await AbandonQuietlyAsync(token, ctx.CallerSubjectHash).ConfigureAwait(false);
            ThrowEntityScopeViolation(entry);
        }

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

        // Serialize with the inner tool's own JsonSerializerOptions so the
        // cached payload round-trips through the same converter pipeline
        // the model originally saw (round 10 finding: a separate web-default
        // options instance could drift from custom converters the raw tool
        // registered). Fall back to JsonOptions if the inner exposes a null
        // (defensive — AIFunction.JsonSerializerOptions is non-null per
        // contract, but Microsoft.Extensions.AI marks neither the getter
        // nor its return non-nullable).
        var resultJson = JsonSerializer.Serialize(innerResult, _inner.JsonSerializerOptions ?? JsonOptions);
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
        // Same cross-tool-replay guard as HandleGrantedAsync, but the
        // already-completed row is durable and not in-flight so no Abandon
        // is required (and the path stays sync). Crucially we must NOT
        // return the cached payload on a tool mismatch: returning it
        // would let confirm.B replay confirm.A's prior result.
        if (HasToolBindingMismatch(entry, activity))
        {
            ThrowToolBindingMismatch(entry);
        }

        EnsureEntityOwnership(ctx, entry);

        LogAlreadyCompleted(_inner.Name);
        AiSafetyTelemetry.TokenIdempotentHit.Add(1, BuildToolTags());

#pragma warning disable S125 // Explanatory narrative comment; not commented-out code.
        // Returning the cached payload as a JsonElement keeps the asymmetry vs
        // Granted explicit: Granted returns the inner tool's typed value;
        // AlreadyCompleted returns the deserialized JSON snapshot. Callers that
        // need a typed value must re-deserialize; in practice the FunctionInvoker
        // serializes either shape back to the model identically.
#pragma warning restore S125
        var json = entry.ResultPayloadJson ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Predicate form of the partner-WritePreview re-check. Emits the
    /// anti-enum bypass telemetry/log on mismatch (so the side-effect surface
    /// is in one place) but does NOT throw. Callers decide whether to perform
    /// rollback (e.g., AbandonAsync on the Granted path) before surfacing the
    /// mismatch via <see cref="ThrowToolBindingMismatch"/>. Splitting the
    /// check from the throw keeps the rollback in the caller without
    /// resorting to a catch of <see cref="AiSafetyInvariantViolationException"/>
    /// (which architecture tests forbid outside CitationValidatingChatClient)
    /// and lets the caller <c>await</c> the abandon — fire-and-forget would
    /// race against a legitimate confirm on the original partner pair.
    /// </summary>
    private bool HasToolBindingMismatch(ConfirmationTokenEntry entry, Activity? activity)
    {
        if (string.Equals(entry.ToolName, _partnerPreviewToolName, StringComparison.Ordinal))
        {
            return false;
        }

        var tags = BuildAntiEnumTags();
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, "ToolBindingMismatch");
        LogToolBindingMismatch(_inner.Name, _partnerPreviewToolName, entry.ToolName);
        return true;
    }

    [DoesNotReturn]
    private void ThrowToolBindingMismatch(ConfirmationTokenEntry entry) =>
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.WriteRequiresPreview,
            AntiEnumMessage(_inner.Name));

    private async Task AbandonQuietlyAsync(string token, string callerSubjectHash)
    {
        try
        {
            await _store.AbandonAsync(token, callerSubjectHash, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogAbandonFailed(ex, _inner.Name, ex.GetType().FullName ?? "unknown");
        }
    }

    private object? RejectMalformedPayloadHash(Activity? activity, int presentedLength)
    {
        var tags = BuildAntiEnumTags();
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, "MalformedPayloadHash");
        // NEVER log the raw presented value here — payload_hash is
        // attacker-controlled at the HTTP boundary. Log only the bounded
        // length so operators have a triage signal without log flooding.
        LogMalformedPayloadHash(_inner.Name, presentedLength);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.WriteRequiresPreview,
            AntiEnumMessage(_inner.Name));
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
        if (HasEntityScopeViolation(ctx, entry))
        {
            ThrowEntityScopeViolation(entry);
        }
    }

    /// <summary>
    /// Predicate form of the entity-scope re-check at confirm time. Mirrors
    /// <c>SafetyAIFunction</c>'s preview-time scope enforcement against the
    /// descriptor's <see cref="EntityScopeRequirement"/>:
    /// <list type="bullet">
    /// <item><description><see cref="EntityScopeRequirement.RequiresEntityClaim"/>
    /// with a bound entity on the entry — verifies the principal still holds a
    /// matching entity claim.</description></item>
    /// <item><description><see cref="EntityScopeRequirement.RequiresHouseholdClaim"/> —
    /// verifies the principal still holds at least one non-empty household
    /// claim. Round 11 finding (AB#669): a user who lost their household claim
    /// between preview and confirm could otherwise still execute the cached
    /// write.</description></item>
    /// <item><description><see cref="EntityScopeRequirement.CallerOwned"/> —
    /// verifies the principal is still an authenticated caller whose object id
    /// matches the request's caller hash, that the token was issued to that
    /// caller hash, and that no entity is bound to it.</description></item>
    /// </list>
    /// Emits the bypass telemetry/log on failure (so callers can rely on a
    /// single side-effect surface) but does NOT throw. Callers decide whether
    /// to perform rollback (e.g., AbandonAsync on the Granted path) before
    /// surfacing the EntityScopeViolation through
    /// <see cref="ThrowEntityScopeViolation"/>. Splitting the check from the
    /// throw keeps the rollback path inside the caller without resorting to a
    /// catch of <see cref="AiSafetyInvariantViolationException"/> (which
    /// architecture tests forbid outside CitationValidatingChatClient).
    /// </summary>
    private bool HasEntityScopeViolation(AiRequestContext ctx, ConfirmationTokenEntry entry)
    {
        switch (_descriptor.EntityScope)
        {
            case EntityScopeRequirement.RequiresEntityClaim:
                if (string.IsNullOrWhiteSpace(entry.EntityId))
                {
                    return false;
                }

                if (EntityClaimMatcher.PrincipalHasMatchingEntityClaim(ctx.Principal, entry.EntityId))
                {
                    return false;
                }

                EmitEntityScopeBypass(entry.EntityId, "entity_revoked_post_issue");
                return true;

            case EntityScopeRequirement.RequiresHouseholdClaim:
                if (EntityClaimMatcher.PrincipalHasHouseholdClaim(ctx.Principal))
                {
                    return false;
                }

                EmitEntityScopeBypass(entry.EntityId, "household_revoked_post_issue");
                return true;

            case EntityScopeRequirement.CallerOwned:
                return HasCallerOwnedViolation(ctx, entry);

            case EntityScopeRequirement.None:
            case EntityScopeRequirement.Unknown:
            default:
                // Registry validation forbids None/Unknown for Confirm tools at
                // startup; surface as a defensive InvalidOperationException
                // rather than silently allowing the write.
                throw new InvalidOperationException(
                    $"Tool '{_inner.Name}' has invalid EntityScope '{_descriptor.EntityScope}'. " +
                    "Registry validation should have rejected this descriptor at startup.");
        }
    }

    /// <summary>
    /// Confirm-time check for <see cref="EntityScopeRequirement.CallerOwned"/>:
    /// the confirming principal must still be an authenticated caller with a
    /// valid object id matching the request's caller hash, the token must have
    /// been issued to that same caller hash, and no entity may be bound to it
    /// (a caller-owned preview never binds one). The store's claim already
    /// rejects another caller's token; the caller-hash comparison here is
    /// defence in depth.
    /// </summary>
    private bool HasCallerOwnedViolation(AiRequestContext ctx, ConfirmationTokenEntry entry)
    {
        var reason = EntityClaimMatcher.CallerOwnedTokenViolation(
            ctx.Principal, ctx.CallerSubjectHash, entry.CallerSubjectHash, entry.EntityId);
        if (reason is null)
        {
            return false;
        }

        // Never log the bound value for a caller-owned tool: it could only
        // have come from a model-supplied argument.
        EmitEntityScopeBypass(entityId: null, reason);
        return true;
    }

    private void EnforceCallerOwnedBeforeClaim(AIFunctionArguments arguments, AiRequestContext ctx, Activity? activity)
    {
        // JsonSchema is the augmented schema, so the two security arguments count as declared.
        var reason = EntityClaimMatcher.CallerOwnedInvocationViolation(
            ctx.Principal, ctx.CallerSubjectHash, arguments, JsonSchema);
        if (reason is null)
        {
            return;
        }

        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantEntityScope },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, reason },
        };
        AiSafetyTelemetry.EntityScopeBlocked.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmOutcome, CALLER_OWNED_REJECTED_OUTCOME);
        LogCallerOwnedPreClaimRejected(
            _inner.Name, _descriptor.Scope, _descriptor.EntityScope.ToString(), ctx.CallerSubjectHash, reason);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.EntityScopeViolation,
            $"Tool '{_inner.Name}' rejected: {reason}.");
    }

    private void EmitEntityScopeBypass(string? entityId, string reason)
    {
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantEntityScope },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, reason },
        };
        AiSafetyTelemetry.EntityScopeBlocked.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        LogEntityRecheckFailed(_inner.Name, entityId ?? string.Empty, reason);
    }

    [DoesNotReturn]
    private void ThrowEntityScopeViolation(ConfirmationTokenEntry entry) =>
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.EntityScopeViolation,
            _descriptor.EntityScope == EntityScopeRequirement.CallerOwned
                ? $"Tool '{_inner.Name}' rejected: this confirmation token could not be matched to the verified caller."
                : $"Tool '{_inner.Name}' rejected: caller no longer owns the entity bound to this confirmation token.");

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

    private object? ThrowAntiEnum(ConfirmTokenClaimKind outcome, AiRequestContext ctx, string hash)
    {
        var tags = BuildAntiEnumTags();
        AiSafetyTelemetry.PreviewRequired.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
        // `hash` is the SERVER-RECOMPUTED canonical hash (call sites pass
        // the recomputed value because that's what was passed to ClaimAsync
        // and is what the store keyed on). The presented hash never reaches
        // this method — round 6 made the recomputed value the authoritative
        // input. Both have the same bounded format (64 lowercase hex chars),
        // so length logging is safe and constant-size regardless of which
        // is in scope. Logging only the length avoids leaking either a
        // user-args fingerprint (recomputed) or attacker-controlled input
        // (presented) into operator logs.
        LogClaimRejected(outcome.ToString(), _inner.Name, ctx.CallerSubjectHash, hash.Length);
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
