namespace RajFinancial.Api.Middleware;

/// <summary>
///     Checks header names and values before middleware writes them to a response, so a value
///     carrying CR, LF or another control character can never split the header block
///     (HTTP response splitting, CWE-113).
/// </summary>
/// <remarks>
///     The worker's <c>HttpHeadersCollection</c> already throws on CR, LF and NUL in a value and on
///     a name that is not a token, but it accepts other control characters (for example DEL) and
///     non-ASCII text, which Kestrel then rejects; and throwing from an error handler would lose
///     the error response. Callers check first and drop the header instead.
/// </remarks>
internal static class HttpHeaderValidator
{
    /// <summary>Stands in for a rejected header name in logs, so the name itself is never logged.</summary>
    public const string InvalidNamePlaceholder = "(invalid header name)";

    /// <summary>The non-alphanumeric <c>tchar</c> characters of RFC 9110 §5.6.2.</summary>
    private const string TOKEN_SYMBOLS = "!#$%&'*+-.^_`|~";

    /// <summary>The only control character allowed inside a field value (RFC 9110 §5.5).</summary>
    private const char HORIZONTAL_TAB = '\t';

    /// <summary>The lowest and highest characters allowed in a value besides tab: SP to '~'.</summary>
    private const char FIRST_VALUE_CHAR = ' ';
    private const char LAST_VALUE_CHAR = '~';

    /// <summary>The prefixes of the rate-limit headers an error response may carry.</summary>
    private static readonly string[] AllowedErrorHeaderPrefixes =
    [
        HttpHeaderNames.RateLimitPrefix,
        HttpHeaderNames.LegacyRateLimitPrefix
    ];

    /// <summary>Returns <c>true</c> when <paramref name="name"/> is a non-empty RFC 9110 token.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.All(IsTokenChar);

    /// <summary>
    ///     Returns <c>true</c> when <paramref name="value"/> holds only visible ASCII, space and
    ///     horizontal tab: no CR, LF, NUL, DEL, C1 control, line separator or any non-ASCII text.
    /// </summary>
    public static bool IsValidValue(string? value) =>
        value is not null && value.All(IsValueChar);

    /// <summary>
    ///     Returns <c>true</c> only for the headers an error response may take from a caller:
    ///     <c>Retry-After</c> and the rate-limit headers (<c>RateLimit-*</c>, <c>X-RateLimit-*</c>),
    ///     in any case. Everything else (framing, session, redirect, CORS, caching and security
    ///     headers among them) is owned by the writer, the server or other middleware.
    /// </summary>
    public static bool IsAllowedErrorHeader(string name)
    {
        if (string.Equals(name, HttpHeaderNames.RetryAfter, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var prefix in AllowedErrorHeaderPrefixes)
        {
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Returns <paramref name="name"/> when it is a valid token, otherwise
    ///     <see cref="InvalidNamePlaceholder"/>, so a rejected name cannot inject into logs.
    /// </summary>
    public static string ToLoggableName(string? name) =>
        IsValidName(name) ? name! : InvalidNamePlaceholder;

    private static bool IsTokenChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || TOKEN_SYMBOLS.Contains(c);

    private static bool IsValueChar(char c) =>
        c == HORIZONTAL_TAB || c is >= FIRST_VALUE_CHAR and <= LAST_VALUE_CHAR;
}
