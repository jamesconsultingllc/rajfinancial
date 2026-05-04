using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Thrown by <see cref="SafetyAIFunction"/> when a tool invocation fails an
/// AI safety invariant (AC3 entity-scope, AC4 preview-required, etc.).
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
/// </remarks>
internal sealed class AiSafetyInvariantViolationException : BusinessRuleException
{
    internal AiSafetyInvariantViolationException(string errorCode, string message)
        : base(errorCode, message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
    }
}
