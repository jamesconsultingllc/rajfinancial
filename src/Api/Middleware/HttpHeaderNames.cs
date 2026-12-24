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

    /// <summary>HTTP <c>ETag</c> header (RFC 9110 §8.8.3).</summary>
    public const string ETag = "ETag";

    /// <summary>HTTP <c>If-Match</c> header (RFC 9110 §13.1.1).</summary>
    public const string IfMatch = "If-Match";

    /// <summary>Prefix of the IETF <c>RateLimit-*</c> headers (for example <c>RateLimit-Policy</c>).</summary>
    public const string RateLimitPrefix = "RateLimit-";

    /// <summary>Prefix of the older <c>X-RateLimit-*</c> headers (for example <c>X-RateLimit-Remaining</c>).</summary>
    public const string LegacyRateLimitPrefix = "X-RateLimit-";
}

