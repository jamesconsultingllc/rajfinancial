namespace RajFinancial.Api.Middleware;

/// <summary>
///     Canonical HTTP header names used across middleware, functions, and helpers.
///     Prefer these constants over string literals to avoid typos and
///     inconsistent casing.
/// </summary>
internal static class HttpHeaderNames
{
    /// <summary>HTTP <c>Content-Type</c> header.</summary>
    public const string ContentType = "Content-Type";

    /// <summary>HTTP <c>Authorization</c> header.</summary>
    public const string Authorization = "Authorization";

    /// <summary>Bearer scheme prefix (with trailing space) for the <c>Authorization</c> header.</summary>
    public const string BearerSchemePrefix = "Bearer ";

    /// <summary>HTTP <c>Retry-After</c> header (RFC 7231 §7.1.3).</summary>
    public const string RetryAfter = "Retry-After";

    /// <summary>HTTP <c>Content-Length</c> header.</summary>
    public const string ContentLength = "Content-Length";

    /// <summary>HTTP <c>Transfer-Encoding</c> header.</summary>
    public const string TransferEncoding = "Transfer-Encoding";

    /// <summary>HTTP <c>Set-Cookie</c> header.</summary>
    public const string SetCookie = "Set-Cookie";

    /// <summary>HTTP <c>Location</c> header.</summary>
    public const string Location = "Location";

    /// <summary>HTTP <c>Connection</c> header.</summary>
    public const string Connection = "Connection";
}

