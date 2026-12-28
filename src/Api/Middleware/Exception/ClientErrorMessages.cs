namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
///     Fixed, client-facing messages for error responses whose text must not depend on the
///     exception that caused them (OWASP A10:2025, AB#1234).
/// </summary>
/// <remarks>
///     <para>
///         401 and 403 responses never say why access was refused, 5xx responses never carry
///         exception detail, and framework exception messages (for example from
///         <c>System.Text.Json</c>) are never forwarded. The exception's own message is still
///         logged. Clients localize by <c>code</c>; these English texts are the fallback.
///     </para>
///     <para>
///         The messages of <see cref="NotFoundException" />, <see cref="ValidationException" />,
///         <see cref="ConflictException" />, <see cref="BusinessRuleException" />,
    ///         <see cref="PreconditionException" /> and
///         <see cref="RateLimitedException" /> are client-facing by contract: they are written for
///         the caller and may only interpolate values the caller supplied.
///     </para>
/// </remarks>
internal static class ClientErrorMessages
{
    /// <summary>401 - sent with <see cref="MiddlewareErrorCodes.AuthRequired" />.</summary>
    public const string AuthRequired = "Authentication is required.";

    /// <summary>403 - sent with <see cref="MiddlewareErrorCodes.AuthForbidden" />.</summary>
    public const string AuthForbidden = "You do not have permission to perform this action.";

    /// <summary>409 - sent with <see cref="MiddlewareErrorCodes.DbConcurrencyConflict" />.</summary>
    public const string DbConcurrencyConflict = "The resource was modified concurrently. Please reload and retry.";

    /// <summary>500 - sent with <see cref="MiddlewareErrorCodes.ConfigurationError" />.</summary>
    public const string ConfigurationError = "Service configuration error";

    /// <summary>500 - sent with <see cref="MiddlewareErrorCodes.InternalError" />, including the fallback body.</summary>
    public const string InternalError = "An unexpected error occurred";

    /// <summary>400 - a request body that is not valid JSON or has a field of the wrong type.</summary>
    public const string InvalidRequestBody = "The request body is not valid JSON, or a field has the wrong type.";
}
