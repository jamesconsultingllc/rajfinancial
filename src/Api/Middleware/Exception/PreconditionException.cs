namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Exception thrown when a change does not name the current version of a resource.
/// Maps to HTTP 428 Precondition Required (RFC 6585) when the version is missing, and to
/// HTTP 412 Precondition Failed (RFC 9110) when it is no longer current.
/// </summary>
public class PreconditionException(string errorCode, string message) : System.Exception(message)
{
    public string ErrorCode { get; } = errorCode;

    /// <summary><c>true</c> when the request did not send the version at all.</summary>
    public bool IsMissing { get; init; }
}
