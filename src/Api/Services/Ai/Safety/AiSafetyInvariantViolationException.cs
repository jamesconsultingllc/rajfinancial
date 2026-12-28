using System.Collections.Frozen;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Thrown by <see cref="SafetyAIFunction"/> when a tool invocation fails an
/// AI safety invariant (AC3 entity-scope, AC4 preview-required, etc.), by
/// <see cref="CitationValidatingChatClient"/> when a response fails citation
/// validation (AC1) or streaming is requested fail-closed (AC1), and by
/// <c>AiAskAttachmentGate</c> when an Ask request carries attachments while
/// the attachment gate is off (<c>AI_ASK_ATTACHMENTS_DISABLED</c>, AB#1137).
/// </summary>
/// <remarks>
/// <para>
/// Inherits from <see cref="BusinessRuleException"/> so the central
/// <c>ExceptionMiddleware</c> maps it to HTTP 422 with the
/// <c>AiSafetyErrorCodes.*</c> code in the API error envelope without any
/// extra wiring. Without this inheritance, callers would receive a 500 and
/// the safety error code would be lost.
/// </para>
/// <para>
/// The exception type — not message text — is the wire contract; metric and
/// log labels read <see cref="BusinessRuleException.ErrorCode"/>. Message
/// strings are sanitized for inclusion in activity events but MUST NOT be
/// assumed PII-free by callers.
/// </para>
/// <para>
/// <b>Citation-validation throws (PR-A4):</b> when thrown by
/// <see cref="CitationValidatingChatClient"/> for
/// <see cref="AiSafetyErrorCodes.CitationValidationFailed"/>,
/// <see cref="Failure"/> carries the structured
/// <see cref="ValidationFailure"/> metadata so retry decorators can build
/// corrective prompts without parsing the message text. Other throw sites
/// for the same error code (e.g. <c>AiAskService</c> when the model returns
/// a malformed/empty body) use the 2-arg constructor and leave
/// <see cref="Failure"/> null. <see cref="Failure"/> is also null for
/// non-citation invariants (streaming-rejected, entity-scope violations,
/// etc.).
/// </para>
/// </remarks>
internal sealed class AiSafetyInvariantViolationException : BusinessRuleException
{
    internal AiSafetyInvariantViolationException(string errorCode, string message)
        : this(errorCode, message, failure: null)
    {
    }

    internal AiSafetyInvariantViolationException(
        string errorCode,
        string message,
        ValidationFailure? failure)
        : base(errorCode, message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        Failure = failure;
    }

    /// <summary>
    /// Creates the <see cref="AiSafetyErrorCodes.CitationValidationFailed"/> exception for a
    /// response that failed citation validation, with the fixed client message
    /// <see cref="AiSafetyClientMessages.CitationValidationFailed"/>: the failure's kind and
    /// reason code travel on <see cref="Failure"/>, never in the message.
    /// </summary>
    internal static AiSafetyInvariantViolationException ForCitationFailure(ValidationFailure failure) =>
        new(AiSafetyErrorCodes.CitationValidationFailed, AiSafetyClientMessages.CitationValidationFailed, failure);

    /// <summary>
    /// Creates a tool-safety rejection whose client message is fixed by its error code, so no
    /// caller can put a tool name or a reason into it. Those go to the log at the throw site.
    /// </summary>
    internal static AiSafetyInvariantViolationException ForCode(string errorCode) =>
        new(errorCode, errorCode switch
        {
            AiSafetyErrorCodes.WriteRequiresPreview => AiSafetyClientMessages.WriteRequiresPreview,
            AiSafetyErrorCodes.ConfirmTokenExpired => AiSafetyClientMessages.ConfirmTokenExpired,
            AiSafetyErrorCodes.ConfirmInFlight => AiSafetyClientMessages.ConfirmInFlight,
            AiSafetyErrorCodes.ConfirmExecutionIncomplete => AiSafetyClientMessages.ConfirmExecutionIncomplete,
            AiSafetyErrorCodes.EntityScopeViolation => AiSafetyClientMessages.EntityScopeViolation,
            _ => throw new ArgumentOutOfRangeException(nameof(errorCode), errorCode,
                "No fixed client message for this error code."),
        });

    /// <summary>
    /// The entity-scope rejection of a caller-owned tool, with the fixed client message of its
    /// error code.
    /// </summary>
    internal static AiSafetyInvariantViolationException ForCallerOwnedRejection(string reasonCode) =>
        new(AiSafetyErrorCodes.EntityScopeViolation, AiSafetyClientMessages.EntityScopeViolation)
        {
            ReasonCode = Known(reasonCode),
        };

    /// <summary>
    /// The entity-scope rejection of a claimed token that no longer matches the verified caller of
    /// a caller-owned action.
    /// </summary>
    internal static AiSafetyInvariantViolationException ForCallerOwnedTokenMismatch(string reasonCode) =>
        new(AiSafetyErrorCodes.EntityScopeViolation, AiSafetyClientMessages.CallerOwnedTokenMismatch)
        {
            ReasonCode = Known(reasonCode),
        };

    /// <summary>
    /// Why a caller-owned call was refused, as one of the <see cref="CallerOwnedReasonCodes"/>;
    /// otherwise <c>null</c>. It is for the code that catches the exception and for the log, and
    /// never for a response body, the model or a span.
    /// </summary>
    internal string? ReasonCode { get; private init; }

    private static readonly FrozenSet<string> CallerOwnedReasonCodes = new[]
    {
        AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated,
        AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid,
        AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch,
        AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument,
        AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable,
        AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared,
        AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch,
        AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentEmbeddedJson,
        AiSafetyTelemetry.ErrorTypeCallerOwnedEntityBound,
    }.ToFrozenSet(StringComparer.Ordinal);

    // The value is not repeated in the error: anything outside the set may hold request text.
    private static string Known(string reasonCode) =>
        CallerOwnedReasonCodes.Contains(reasonCode)
            ? reasonCode
            : throw new ArgumentOutOfRangeException(nameof(reasonCode), "Not a caller-owned reason code.");

    /// <summary>
    /// Structured citation-validation failure metadata when this exception
    /// was thrown for <see cref="AiSafetyErrorCodes.CitationValidationFailed"/>.
    /// Null for other safety invariant violations (streaming-rejected,
    /// entity-scope, preview-missing, etc.).
    /// </summary>
    /// <remarks>
    /// PR-A4 retry consumers MUST use this property — never parse the
    /// exception message — so the corrective prompt is built from typed,
    /// PII-safe enum metadata only.
    /// </remarks>
    internal ValidationFailure? Failure { get; }
}
