namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Stable error codes for AI safety-invariant violations (B2 / AB#649).
/// </summary>
/// <remarks>
/// Returned in the API error envelope so the React client can map each
/// violation to a localized message. The values are wire contract; do not
/// rename without a coordinated client release.
/// </remarks>
public static class AiSafetyErrorCodes
{
    /// <summary>Free-text numeric content appeared in the response outside the typed citations[] block (AC1).</summary>
    public const string CitationValidationFailed = "AI_CITATION_VALIDATION_FAILED";

    /// <summary>The configured (provider, model) pair lacks structured-output capability (AC2).</summary>
    public const string ProviderLacksStructuredOutput = "AI_PROVIDER_LACKS_STRUCTURED_OUTPUT";

    /// <summary>Tool invocation failed entity-scope authorization (AC3).</summary>
    public const string EntityScopeViolation = "AI_ENTITY_SCOPE_VIOLATION";

    /// <summary>A write tool was invoked without a prior preview/confirmation token (AC4).</summary>
    public const string WriteRequiresPreview = "AI_WRITE_REQUIRES_PREVIEW";

    /// <summary>A confirmation token was presented after its TTL expired (AC5).</summary>
    public const string ConfirmTokenExpired = "AI_CONFIRM_TOKEN_EXPIRED";

    /// <summary>A confirmation token was reused within its TTL — caller receives the cached idempotent result (AC5).</summary>
    public const string ConfirmTokenReused = "AI_CONFIRM_TOKEN_REUSED";

    /// <summary>The structured payload presented at confirm time does not hash-match the payload that issued the token (AC5).</summary>
    public const string ConfirmPreviewHashMismatch = "AI_CONFIRM_PREVIEW_HASH_MISMATCH";

    /// <summary>A confirmation token is currently in-flight (another caller is executing the same write).</summary>
    public const string ConfirmInFlight = "AI_CONFIRM_IN_FLIGHT";

    /// <summary>Execution against the in-flight token did not complete; safe state cannot be inferred — caller must retry rather than re-execute (AC5).</summary>
    public const string ConfirmExecutionIncomplete = "AI_CONFIRM_EXECUTION_INCOMPLETE";

    /// <summary>
    /// Streaming chat responses cannot be citation-validated; the citation
    /// decorator rejects streaming requests fail-closed (B2 v3 blocker #5).
    /// Buffered reconstruction is a separate feature and intentionally out of scope.
    /// </summary>
    public const string StreamingNotSupported = "AI_STREAMING_NOT_SUPPORTED";

    /// <summary>
    /// Sentinel key in <c>ChatOptions.AdditionalProperties</c> that opts a
    /// single chat call out of citation validation (B2 v4 blocker #3, Option B).
    /// When the key is present and the value is the boolean <c>true</c>, the
    /// citation decorator delegates straight to the inner client without
    /// inspecting, deserializing, or logging the response. The streaming gate
    /// is also bypassed so legacy / freeform / non-<see cref="object"/>-shaped
    /// AI features can flow through the same singleton pipeline without being
    /// forced into the <c>AiAnsweredQuestion</c> contract.
    /// </summary>
    /// <remarks>
    /// Intentionally namespaced under <c>raj.ai.safety</c> so the key cannot
    /// collide with provider-defined options. Setting this flag is reserved
    /// for callers inside the <c>RajFinancial.Api.Services.Ai</c> namespace —
    /// arbitrary downstream callers MUST NOT opt out of citation validation,
    /// as that would defeat AC1 by accident.
    /// </remarks>
    public const string BypassCitationValidationKey = "raj.ai.safety.skip_citation";

    /// <summary>The /api/ai/ask request body is missing the required question field (PR-A3.5).</summary>
    public const string AskQuestionRequired = "AI_ASK_QUESTION_REQUIRED";

    /// <summary>The /api/ai/ask question exceeded the maximum allowed length (PR-A3.5).</summary>
    public const string AskQuestionTooLong = "AI_ASK_QUESTION_TOO_LONG";

    /// <summary>
    /// A multimodal Ask attachment used a media type that is not in the configured
    /// allow-list. Maps to HTTP 415. (AB#688)
    /// </summary>
    public const string AskAttachmentUnsupportedMediaType = "AI_ASK_ATTACHMENT_UNSUPPORTED_MEDIA_TYPE";

    /// <summary>
    /// A single multimodal Ask attachment exceeded the per-attachment byte limit. Maps to
    /// HTTP 413. (AB#688)
    /// </summary>
    public const string AskAttachmentTooLarge = "AI_ASK_ATTACHMENT_TOO_LARGE";

    /// <summary>
    /// The multimodal Ask request as a whole exceeded the total-payload byte limit. Maps
    /// to HTTP 413. (AB#688)
    /// </summary>
    public const string AskTotalPayloadTooLarge = "AI_ASK_TOTAL_PAYLOAD_TOO_LARGE";

    /// <summary>
    /// The multimodal Ask request supplied more attachments than the configured maximum.
    /// Maps to HTTP 413. (AB#688)
    /// </summary>
    public const string AskAttachmentLimitExceeded = "AI_ASK_ATTACHMENT_LIMIT_EXCEEDED";

    /// <summary>
    /// The multimodal Ask request was not a parseable <c>multipart/form-data</c> body
    /// (missing/invalid Content-Type boundary, empty body, duplicate <c>question</c>
    /// parts). A missing <c>question</c> part instead returns
    /// <see cref="AskQuestionRequired"/>. Maps to HTTP 400. (AB#688)
    /// </summary>
    public const string AskMultimodalMalformedRequest = "AI_ASK_MULTIMODAL_MALFORMED_REQUEST";

    /// <summary>
    /// The multimodal Ask request carried one or more attachments while the server-side
    /// attachment gate (<c>Ai:Safety:Multimodal:AllowAttachments</c>) is off, which is the
    /// default. The request is refused before anything reaches the model provider. Maps to
    /// HTTP 422. (AB#1137)
    /// </summary>
    public const string AskAttachmentsDisabled = "AI_ASK_ATTACHMENTS_DISABLED";

    /// <summary>Multimodal Ask rejected the request with no recognized public Ask error code.</summary>
    public const string AskRejected = "AI_ASK_REJECTED";
}
