namespace RajFinancial.Api.Middleware.Exception;

/// <summary>Why <see cref="ApiErrorResponseWriter"/> dropped an extra header from an error response.</summary>
internal enum HeaderRejectionReason
{
    /// <summary>The name is not an RFC 9110 token.</summary>
    InvalidName,

    /// <summary>The name is a token but not one an error response may carry
    /// (see <see cref="HttpHeaderValidator.IsAllowedErrorHeader"/>).</summary>
    NotAllowed,

    /// <summary>The value holds a character other than visible ASCII, SP or HTAB.</summary>
    InvalidValue,

    /// <summary>The header collection threw while storing it (for example a typed header whose
    /// value does not parse).</summary>
    Refused
}

/// <summary>One header dropped from an error response.</summary>
/// <param name="HeaderName">The header's name, or <see cref="HttpHeaderValidator.InvalidNamePlaceholder"/>
/// when it is not a token, so a rejected name cannot inject into logs.</param>
/// <param name="Reason">Why it was dropped.</param>
/// <param name="ExceptionType">For <see cref="HeaderRejectionReason.Refused"/>, the type name of the
/// exception the collection threw. Never its message, which can echo the value.</param>
internal readonly record struct HeaderRejection(
    string HeaderName,
    HeaderRejectionReason Reason,
    string? ExceptionType = null);
