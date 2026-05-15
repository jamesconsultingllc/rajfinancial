using System.Net;

namespace RajFinancial.Client.Core.Services.Api;

/// <summary>
/// Thrown by <see cref="IApiClient"/> implementations when the server responds with a
/// non-success status code, or when the response body cannot be deserialized.
/// </summary>
/// <remarks>
/// Carries the HTTP <see cref="StatusCode"/> plus a short body excerpt so the UI can
/// distinguish 401/403/5xx without parsing the message. The full body is not retained
/// to avoid leaking large payloads or PII into logs.
/// </remarks>
public sealed class ApiClientException : Exception
{
    /// <summary>HTTP status code returned by the server, when one is available.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>Up to ~512 chars of the response body, for diagnostics.</summary>
    public string? BodyExcerpt { get; }

    /// <summary>Creates a new <see cref="ApiClientException"/>.</summary>
    public ApiClientException(string message, HttpStatusCode? statusCode = null, string? bodyExcerpt = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
        BodyExcerpt = bodyExcerpt;
    }
}
