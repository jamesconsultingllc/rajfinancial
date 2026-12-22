using System.Net;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>What <see cref="ErrorResponsePublisher"/> managed to send.</summary>
internal enum ErrorResponseResult
{
    /// <summary>Nothing: every write failed, or the response had already started.</summary>
    NotPublished,

    /// <summary>The response chosen for the exception.</summary>
    Mapped,

    /// <summary>The fixed 500 body, because the chosen response could not be written.</summary>
    Fallback
}

/// <summary>The result of answering one exception, for telemetry and for the rethrow decision.</summary>
/// <param name="Result">What was sent.</param>
/// <param name="StatusCode">
/// The status the client gets, or <c>null</c> when it is not known. When nothing was published it is
/// the status of a response that had already started, which can no longer change. If none had
/// started, the host answers the rethrown exception and this middleware does not see with what.
/// </param>
/// <param name="WriteFailure">
/// Why the chosen response was not written, or <c>null</c> when it was, or was never attempted. Its
/// message can carry response or connection detail: record it only redacted.
/// </param>
internal readonly record struct ErrorResponseOutcome(
    ErrorResponseResult Result,
    int? StatusCode,
    System.Exception? WriteFailure)
{
    public bool IsPublished => Result != ErrorResponseResult.NotPublished;

    /// <summary>True when the client did not get the response chosen for the exception.</summary>
    public bool IsFailure => Result != ErrorResponseResult.Mapped;

    public static ErrorResponseOutcome Mapped(HttpStatusCode statusCode) =>
        new(ErrorResponseResult.Mapped, (int)statusCode, WriteFailure: null);

    public static ErrorResponseOutcome Fallback(System.Exception writeFailure) =>
        new(ErrorResponseResult.Fallback, (int)HttpStatusCode.InternalServerError, writeFailure);

    public static ErrorResponseOutcome NotPublished(int? startedStatusCode, System.Exception? writeFailure) =>
        new(ErrorResponseResult.NotPublished, startedStatusCode, writeFailure);
}
