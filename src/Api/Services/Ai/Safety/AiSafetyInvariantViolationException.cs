namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Thrown by <see cref="SafetyAIFunction"/> when a tool invocation fails an
/// AI safety invariant (AC3 entity-scope, AC4 preview-required, etc.).
/// </summary>
/// <remarks>
/// The exception type — not message text — is the wire contract; metric and
/// log labels read <see cref="ErrorCode"/>. Message strings are sanitized for
/// inclusion in activity events but MUST NOT be assumed PII-free by callers.
/// </remarks>
internal sealed class AiSafetyInvariantViolationException : Exception
{
    internal AiSafetyInvariantViolationException(string errorCode, string message)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode;
    }

    /// <summary>Stable error code from <c>AiSafetyErrorCodes</c>. Surfaced to clients via the API error envelope.</summary>
    internal string ErrorCode { get; }
}
