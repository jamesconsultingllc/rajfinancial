using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Middleware;

/// <summary>
/// Exception thrown when request validation fails. Maps to HTTP 400, with
/// <c>VALIDATION_FAILED</c> unless <see cref="ErrorCode"/> names a more specific code.
/// </summary>
/// <remarks>
/// <paramref name="message"/> and the messages in <paramref name="errors"/> are sent to the client
/// verbatim: write them for the caller, and interpolate only values the caller supplied. Never
/// build them from another exception's message; pass that exception as
/// <paramref name="innerException"/> so it is logged instead.
/// </remarks>
/// <param name="message">Client-facing summary, usually the first field error.</param>
/// <param name="errors">Client-facing field errors, keyed by field name.</param>
/// <param name="innerException">The exception that caused the failure, logged but never sent.</param>
public class ValidationException(
    string message,
    Dictionary<string, object>? errors = null,
    System.Exception? innerException = null) : System.Exception(message, innerException)
{
    public Dictionary<string, object>? Errors { get; } = errors;

    /// <summary>The stable error code of the response.</summary>
    public string ErrorCode { get; init; } = MiddlewareErrorCodes.ValidationFailed;

    /// <summary>
    ///     What the log calls this failure when <see cref="ErrorCode"/> alone would not tell two cases
    ///     apart. The client still gets <see cref="ErrorCode"/>.
    /// </summary>
    public string? LogCode { get; init; }
}
