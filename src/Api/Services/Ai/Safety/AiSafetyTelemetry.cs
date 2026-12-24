using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Telemetry;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Centralized OpenTelemetry primitives for AI safety invariants (B2 / AB#649).
/// </summary>
/// <remarks>
/// <para>
/// Reuses the <see cref="AiTelemetrySources.Meter"/> instance — per AGENTS.md
/// "Centralized Interceptor Only" the <c>RajFinancial.Api.Ai</c> meter MUST NOT
/// be re-declared. Re-declaring the same meter name causes counters to
/// double-emit.
/// </para>
/// <para>
/// EventId range reserved for safety logging: <b>8100–8199</b> (sub-range of
/// the AI domain's 8000–8999 reservation). Specific reservations:
/// <list type="bullet">
///   <item><c>8101</c> ValidationRejectedFreeTextNumeric (citation/AC1)</item>
///   <item><c>8102</c> ProviderCapabilityRejection (AC2)</item>
///   <item><c>8103</c> EntityScopeViolation (AC3)</item>
///   <item><c>8104</c> PreviewMissingForWriteTool (AC4)</item>
///   <item><c>8105</c> ConfirmTokenReused (AC5, info)</item>
///   <item><c>8106</c> ConfirmTokenExpired (AC5, warn)</item>
///   <item><c>8107</c> BypassAttempt (AC8)</item>
///   <item><c>8108</c> StreamingRejected (citation/AC1, fail-closed gate)</item>
///   <item><c>8109</c> CitationRetryAttempted (citation/AC1, JsonMode strict re-prompt)</item>
///   <item><c>8110</c> ConfirmTokenStoreTransient (PR-C, table CAS retry)</item>
///   <item><c>8111</c> ConfirmTokenStoreRetryExhausted (PR-C, fail-closed)</item>
///   <item><c>8112</c> ConfirmTokenStoreUnavailable (PR-C, table failure)</item>
///   <item><c>8113</c> ConfirmTokenCleanupSkipped (PR-C, gated on Storage.Type=Azure)</item>
///   <item><c>8114</c> ConfirmTokenCleanupCompleted (PR-C, sweep summary)</item>
///   <item><c>8115</c> ConfirmTokenCleanupFailed (PR-C, sweep error)</item>
///   <item><c>8116</c> ConfirmTokenCleanupPageCapReached (PR-C, defensive page cap hit)</item>
///   <item><c>8117</c> ConfirmTokenCleanupBatchFailed (PR-C R8, per-batch best-effort swallow)</item>
///   <item><c>8118</c> ConfirmTokenIssued (PR-D1, info; emitted by <c>ConfirmationTokenIssuer</c>)</item>
///   <item><c>8140</c> RegistrationViolation (AC8 cat 5; emitted by <c>AiToolRegistry</c> validation)</item>
/// </list>
/// </para>
/// <para>
/// Metric tag policy: closed set only —
/// <see cref="TagSafetyInvariant"/>, <see cref="TagToolName"/>,
/// <see cref="TagToolScope"/>, <see cref="TagProviderKey"/>,
/// <see cref="TagCapabilityMode"/>, and <see cref="TagErrorType"/>. New tags
/// MUST be added to this list (and justified as low-cardinality) before use;
/// reviewers should reject PRs that introduce ad-hoc tag names without
/// updating these remarks. <b>Tool-invocation</b> safety counters (those
/// emitted from <c>SafetyAIFunction</c> on a per-tool-call basis) MUST tag
/// both <c>tool.name</c> and <c>tool.scope</c>. The registry keeps a tool name
/// unique across all scopes, ignoring case, so the name identifies the tool;
/// the scope lets dashboards group and filter by area. <b>Request-level</b>
/// counters that fire before any tool resolves (e.g.,
/// <see cref="ProviderCapabilityRejected"/> from
/// <c>CapabilityEnforcingChatClient</c>, and <see cref="BypassAttempt"/>
/// when emitted from that same chat-client decorator with
/// <c>safety.invariant=provider_capability</c>) MUST NOT tag <c>tool.name</c>
/// or <c>tool.scope</c> — they have no specific tool in scope, and
/// fabricating one would mislead dashboards.
/// <see cref="TagCapabilityMode"/> is bounded by the
/// <c>AiStructuredOutputMode</c> enum (4 values) and is therefore safe as a
/// metric label. <c>TagErrorType</c> MUST be a low-cardinality value: either
/// a fixed reason code from a small, enum-like set (e.g.,
/// <c>missing_entity_id_argument</c>, <c>entity_claim_mismatch</c>,
/// <c>missing_household_claim</c>) or an exception type's <c>FullName</c> —
/// never a free-text message. NEVER <c>entity_id</c>, <c>caller_subject</c>,
/// or <c>token_id</c>; identity-bearing data goes on <see cref="Activity"/>
/// tags only.
/// </para>
/// </remarks>
internal static class AiSafetyTelemetry
{
    internal const string SpanValidateResponse = "Ai.Safety.ValidateResponse";
    internal const string SpanAuthorizeTool = "Ai.Safety.AuthorizeTool";
    internal const string SpanIssueToken = "Ai.Safety.IssueToken";
    internal const string SpanConsumeToken = "Ai.Safety.ConsumeToken";
    internal const string SpanCapabilityCheck = "Ai.Safety.CapabilityCheck";

    /// <summary>
    /// PR-A4 round-7 fix (Copilot thread PRRT_kwDOF9HAas6AyQlA): dedicated span
    /// name for the citation retry telemetry emitted by
    /// <c>CitationValidatingChatClient.EmitRetryTelemetry</c>. Previously
    /// reused <see cref="SpanValidateResponse"/>, which caused duplicate
    /// "ValidateResponse" spans per retry (one from EmitRetryTelemetry +
    /// one from the subsequent <c>ValidateOrThrow</c>) and misleadingly
    /// implied a validation outcome before the retry had even run.
    /// </summary>
    internal const string SpanCitationRetry = "Ai.Safety.CitationRetry";

    /// <summary>
    /// PR-C-runtime: span name for the weekly confirmation-token cleanup
    /// timer function (<c>ConfirmTokenCleanupFunction</c>). Wraps the
    /// <c>IConfirmationTokenStore.CleanupExpiredAsync</c> call.
    /// </summary>
    internal const string SpanConfirmTokenCleanup = "Ai.Safety.ConfirmTokenCleanup";

    /// <summary>
    /// Activity-only tag for the cleanup cutoff timestamp (UTC). NEVER use
    /// as a metric label — every distinct timestamp would create a unique
    /// metric series and explode storage.
    /// </summary>
    internal const string TagConfirmCleanupOlderThan = "confirm.cleanup.older_than";

    /// <summary>
    /// Activity-only tag for the number of rows deleted by a single cleanup
    /// invocation. Reachable via the <see cref="ConfirmCleanupRowsDeleted"/>
    /// counter aggregate; emitted as a span tag for per-invocation triage.
    /// </summary>
    internal const string TagConfirmCleanupRowsDeleted = "confirm.cleanup.rows_deleted";

    internal const string TagOutcome = "outcome";
    internal const string OutcomeAllow = "allow";
    internal const string OutcomeReject = "reject";

    internal const string TagSafetyInvariant = "safety.invariant";
    internal const string TagToolName = "tool.name";
    internal const string TagToolScope = "tool.scope";
    internal const string TagProviderKey = "provider.key";
    internal const string TagErrorType = "error.type";
    internal const string TagCapabilityMode = "capability.mode";

    /// <summary>
    /// Activity-only tag for the resolved AI model id. NEVER use as a metric
    /// label — model ids are high-cardinality (per-deployment names, version
    /// suffixes) and would explode metric storage. Spans are sampled and
    /// bounded; metrics are not.
    /// </summary>
    internal const string TagAiModel = "ai.model";

    /// <summary>
    /// Activity-only tag for the 1-based retry attempt index emitted by
    /// <c>CitationValidatingChatClient</c> (PR-A4). Bounded by
    /// <c>AiSafetyOptions.CitationRetryBudget</c> (default 1, validated
    /// in <c>[0, AiSafetyOptions.CitationRetryBudgetMax]</c>) so cardinality is provably small. Kept activity-only —
    /// not a metric tag — because the same data is reachable via the
    /// <c>CitationRetry</c> counter aggregate.
    /// </summary>
    internal const string TagRetryAttempt = "safety.retry_attempt";

    internal const string InvariantNumericTraceability = "numeric_traceability";
    internal const string InvariantEntityScope = "entity_scope";
    internal const string InvariantPreviewConfirm = "preview_confirm";
    internal const string InvariantProviderCapability = "provider_capability";

    // PR-F (AB#661 cat 5): registration-time invariant taxonomy. Locked names —
    // alerts/dashboards filter on safety.invariant + error.type. Keep values
    // stable across releases.
    internal const string InvariantRegistrationUniqueness = "registration_uniqueness";
    internal const string InvariantRegistrationMetadata = "registration_metadata";
    internal const string InvariantRegistrationPairing = "preview_confirm_pairing";

    // PR-F: closed set of error.type values emitted by AiToolRegistry validation.
    internal const string ErrorTypeDuplicateRegistration = "duplicate_registration";
    internal const string ErrorTypeKindUnknown = "kind_unknown";
    internal const string ErrorTypeToolNameInvalid = "tool_name_invalid";
    internal const string ErrorTypeEntityScopeUnknown = "entity_scope_unknown";
    internal const string ErrorTypeEntityScopeNoneOnNonDiagnostic = "entity_scope_none_on_non_diagnostic";
    internal const string ErrorTypeWritePreviewMissingConfirmName = "write_preview_missing_confirm_name";
    internal const string ErrorTypeWritePreviewMissingPayloadType = "write_preview_missing_payload_type";
    internal const string ErrorTypeConfirmNameOnNonWritePreview = "confirm_name_on_non_write_preview";
    internal const string ErrorTypePayloadTypeOnNonWritePreview = "payload_type_on_non_write_preview";
    internal const string ErrorTypeConfirmNotRegistered = "confirm_not_registered";
    internal const string ErrorTypeReferencedKindMismatch = "referenced_kind_mismatch";
    internal const string ErrorTypeConfirmScopeMismatch = "confirm_scope_mismatch";
    internal const string ErrorTypeConfirmDoubleReferenced = "confirm_double_referenced";
    internal const string ErrorTypeOrphanConfirm = "orphan_confirm";
    internal const string ErrorTypeCallerOwnedSchemaOwnerArgument = "caller_owned_schema_owner_argument";
    internal const string ErrorTypeCallerOwnedSchemaUncheckable = "caller_owned_schema_uncheckable";
    internal const string ErrorTypeCallerOwnedSchemaOpen = "caller_owned_schema_open";
    internal const string ErrorTypeCallerOwnedCallerParameterMissing = "caller_owned_caller_parameter_missing";

    // Closed set of error.type / reason values emitted when a
    // EntityScopeRequirement.CallerOwned tool is rejected at invocation or
    // confirm time. Fixed codes only; argument names and values are never
    // part of the reason.
    internal const string ErrorTypeCallerNotAuthenticated = "caller_not_authenticated";
    internal const string ErrorTypeCallerObjectIdInvalid = "caller_object_id_invalid";
    internal const string ErrorTypeCallerSubjectMismatch = "caller_subject_mismatch";
    internal const string ErrorTypeCallerOwnedForbiddenArgument = "caller_owned_forbidden_argument";
    internal const string ErrorTypeCallerOwnedArgumentUncheckable = "caller_owned_argument_uncheckable";
    internal const string ErrorTypeCallerOwnedArgumentUndeclared = "caller_owned_argument_undeclared";
    internal const string ErrorTypeCallerOwnedArgumentTypeMismatch = "caller_owned_argument_type_mismatch";
    internal const string ErrorTypeCallerOwnedArgumentEmbeddedJson = "caller_owned_argument_embedded_json";
    internal const string ErrorTypeCallerOwnedEntityBound = "caller_owned_entity_bound";

    /// <summary>
    /// Activity-only tag identifying the dispatch outcome inside
    /// <c>AiConfirmFunction</c>. The full set of values emitted by the
    /// implementation:
    /// <list type="bullet">
    /// <item><description>Store-claim outcomes (one of the <c>ConfirmTokenClaimKind</c>
    /// names): <c>Granted</c>, <c>AlreadyCompleted</c>, <c>NotFound</c>,
    /// <c>CallerMismatch</c>, <c>HashMismatch</c>, <c>InFlight</c>,
    /// <c>ExecutionIncomplete</c>, <c>Expired</c>.</description></item>
    /// <item><description><c>"MissingArgument"</c> — pre-store rejection when the
    /// caller-supplied <c>confirmation_token</c> or <c>payload_hash</c> arg is
    /// missing or empty.</description></item>
    /// <item><description><c>"MalformedPayloadHash"</c> — pre-store rejection when
    /// <c>payload_hash</c> is present but not a valid SHA-256 lowercase hex string
    /// (boundary format check before <c>ClaimAsync</c>).</description></item>
    /// <item><description><c>"PayloadHashRecomputeMismatch"</c> — the model-presented
    /// <c>payload_hash</c> did not equal the server-recomputed canonical hash of the
    /// request args (round 6 binding-bypass defense).</description></item>
    /// <item><description><c>"ToolBindingMismatch"</c> — a successfully-claimed token
    /// was issued for a Confirm tool whose partner WritePreview differs from this
    /// tool's partner WritePreview (cross-tool replay defense).</description></item>
    /// <item><description><c>"CallerOwnedRejected"</c> — pre-store rejection of a
    /// caller-owned Confirm tool whose caller could not be verified or whose
    /// arguments name another target. Surfaces as <c>EntityScopeViolation</c>,
    /// not through the anti-enum surface: it is decided before any token
    /// lookup, so it reveals nothing about the token.</description></item>
    /// </list>
    /// All MissingArgument / MalformedPayloadHash / PayloadHashRecomputeMismatch /
    /// ToolBindingMismatch / NotFound / CallerMismatch / HashMismatch outcomes are
    /// funneled through the same anti-enum <c>WriteRequiresPreview</c> surface for
    /// clients — only this activity tag distinguishes them for operators.
    /// NEVER use as a metric label — the anti-enumeration policy on
    /// <c>ConfirmTokenClaimResult</c> requires NotFound/CallerMismatch/HashMismatch
    /// to surface IDENTICALLY at the HTTP boundary, and a metric label would
    /// re-enable the enumeration vector through Prometheus or App Insights metric
    /// queries. Operators can still distinguish via this activity-only tag during
    /// incident triage where access to traces is already gated.
    /// </summary>
    internal const string TagConfirmOutcome = "confirm.outcome";

    /// <summary>
    /// Activity-only boolean tag indicating whether <c>AiConfirmFunction</c>
    /// invoked the wrapped inner write tool during this claim. True on
    /// <c>Granted</c>; false on every other outcome including the cache
    /// replay of <c>AlreadyCompleted</c>.
    /// </summary>
    internal const string TagConfirmInnerInvoked = "confirm.inner_invoked";

    internal static ActivitySource? ActivitySource => AiTelemetrySources.ActivitySource;

    /// <summary>The AI-domain meter. Re-exposed (NOT re-declared) so callers don't import telemetry namespace directly.</summary>
    internal static readonly Meter Meter = AiTelemetrySources.Meter;

    internal static Counter<long>? CitationValidationFailed => CitationValidationFailedDeferred.Value;

    private static readonly Deferred<Counter<long>> CitationValidationFailedDeferred = new("ai.safety.citation_validation_failed.count", () =>
        Meter.CreateCounter<long>("ai.safety.citation_validation_failed.count",
            description: "Free-text numeric content rejected by citation validation (AC1)."));

    internal static Counter<long>? ProviderCapabilityRejected => ProviderCapabilityRejectedDeferred.Value;

    private static readonly Deferred<Counter<long>> ProviderCapabilityRejectedDeferred = new("ai.safety.provider_capability_rejected.count", () =>
        Meter.CreateCounter<long>("ai.safety.provider_capability_rejected.count",
            description: "Requests rejected because the (provider, model) lacks structured-output capability (AC2)."));

    internal static Counter<long>? EntityScopeBlocked => EntityScopeBlockedDeferred.Value;

    private static readonly Deferred<Counter<long>> EntityScopeBlockedDeferred = new("ai.safety.entity_scope_blocked.count", () =>
        Meter.CreateCounter<long>("ai.safety.entity_scope_blocked.count",
            description: "Tool invocations blocked by entity-scope enforcement (AC3)."));

    internal static Counter<long>? PreviewRequired => PreviewRequiredDeferred.Value;

    private static readonly Deferred<Counter<long>> PreviewRequiredDeferred = new("ai.safety.preview_required.count", () =>
        Meter.CreateCounter<long>("ai.safety.preview_required.count",
            description: "Write-tool invocations rejected because no prior preview/confirmation token was supplied (AC4)."));

    internal static Counter<long>? TokenIdempotentHit => TokenIdempotentHitDeferred.Value;

    private static readonly Deferred<Counter<long>> TokenIdempotentHitDeferred = new("ai.safety.token_idempotent_hit.count", () =>
        Meter.CreateCounter<long>("ai.safety.token_idempotent_hit.count",
            description: "Confirmation-token reuses within TTL that returned the cached result (AC5)."));

    internal static Counter<long>? TokenExpired => TokenExpiredDeferred.Value;

    private static readonly Deferred<Counter<long>> TokenExpiredDeferred = new("ai.safety.token_expired.count", () =>
        Meter.CreateCounter<long>("ai.safety.token_expired.count",
            description: "Confirmation-token consumption attempts after TTL expiry (AC5)."));

    internal static Counter<long>? BypassAttempt => BypassAttemptDeferred.Value;

    private static readonly Deferred<Counter<long>> BypassAttemptDeferred = new("ai.safety.bypass_attempt.count", () =>
        Meter.CreateCounter<long>("ai.safety.bypass_attempt.count",
            description: "Catch-all counter for any host-level safety invariant violation (AC8)."));

    internal static Counter<long>? CitationRetry => CitationRetryDeferred.Value;

    private static readonly Deferred<Counter<long>> CitationRetryDeferred = new("ai.safety.citation_retry.count", () =>
        Meter.CreateCounter<long>("ai.safety.citation_retry.count",
            description: "Strict re-prompts issued during a single AI request when the first response failed citation validation."));

    internal static Counter<long>? StreamingRejected => StreamingRejectedDeferred.Value;

    private static readonly Deferred<Counter<long>> StreamingRejectedDeferred = new("ai.safety.streaming_rejected.count", () =>
        Meter.CreateCounter<long>("ai.safety.streaming_rejected.count",
            description: "Streaming AI requests rejected by the citation-validation gate (AC1) — streaming cannot be post-hoc validated."));

    internal static Histogram<double>? ConfirmCleanupDuration => ConfirmCleanupDurationDeferred.Value;

    private static readonly Deferred<Histogram<double>> ConfirmCleanupDurationDeferred = new("ai.safety.confirm_cleanup.duration.ms", () =>
        Meter.CreateHistogram<double>("ai.safety.confirm_cleanup.duration.ms",
            unit: "ms",
            description: "Duration of the weekly confirmation-token cleanup sweep (PR-C)."));

    internal static Counter<long>? ConfirmCleanupRowsDeleted => ConfirmCleanupRowsDeletedDeferred.Value;

    private static readonly Deferred<Counter<long>> ConfirmCleanupRowsDeletedDeferred = new("ai.safety.confirm_cleanup.rows_deleted.count", () =>
        Meter.CreateCounter<long>("ai.safety.confirm_cleanup.rows_deleted.count",
            description: "Number of expired confirmation-token rows deleted by the cleanup sweep (PR-C)."));

    internal static Counter<long>? ConfirmCleanupBatchFailed => ConfirmCleanupBatchFailedDeferred.Value;

    private static readonly Deferred<Counter<long>> ConfirmCleanupBatchFailedDeferred = new("ai.safety.confirm_cleanup.batch_failed.count", () =>
        Meter.CreateCounter<long>("ai.safety.confirm_cleanup.batch_failed.count",
            description: "Best-effort cleanup batches that failed and were skipped so the remaining batches/pages could continue (PR-C)."));

    /// <summary>
    /// PR-F (AB#661 cat 5): per-violation counter emitted by
    /// <c>AiToolRegistry</c> during startup metadata validation. Tags:
    /// <see cref="TagSafetyInvariant"/>, <see cref="TagErrorType"/>,
    /// <see cref="TagToolScope"/>, <see cref="TagToolName"/>. Each violation
    /// also throws <see cref="InvalidOperationException"/> (preserving the
    /// existing fail-fast startup contract); the counter exists so abuse
    /// detection / ops dashboards can trend misconfiguration without parsing
    /// unhandled-exception text from the host log.
    /// </summary>
    internal static Counter<long>? RegistrationViolation => RegistrationViolationDeferred.Value;

    private static readonly Deferred<Counter<long>> RegistrationViolationDeferred = new("ai.safety.registration_violation.count", () =>
        Meter.CreateCounter<long>("ai.safety.registration_violation.count",
            description: "AI tool registry invariant violations detected at startup (AC8 cat 5)."));

    internal static IDisposable StartSpan(ILogger logger, string name, out Activity? activity) =>
        AiTelemetrySources.StartSpan(logger, name, out activity);

    internal static void Count(ILogger logger, Counter<long>? counter, TagList tags) =>
        AiTelemetrySources.Emit(logger, () => counter?.Add(1, tags));

    internal static void RecordConfirmCleanupDuration(ILogger logger, double elapsedMs) =>
        AiTelemetrySources.Emit(logger, () => ConfirmCleanupDuration?.Record(elapsedMs));

    internal static void RecordConfirmCleanupRowsDeleted(ILogger logger, long rows) =>
        AiTelemetrySources.Emit(logger, () => ConfirmCleanupRowsDeleted?.Add(rows));

    internal static void RecordConfirmCleanupBatchFailed(ILogger logger) =>
        Count(logger, ConfirmCleanupBatchFailed, default);

    /// <summary>
    /// PR-C-runtime: starts the activity that wraps a single
    /// <c>ConfirmTokenCleanupFunction</c> sweep. Returns <c>null</c> if no
    /// listener is subscribed to <see cref="ActivitySource"/>. Mirrors
    /// <c>RateLimitTelemetry.StartActivity(...)</c>.
    /// </summary>
    internal static IDisposable StartConfirmTokenCleanup(ILogger logger, out Activity? activity) =>
        StartSpan(logger, SpanConfirmTokenCleanup, out activity);
}
