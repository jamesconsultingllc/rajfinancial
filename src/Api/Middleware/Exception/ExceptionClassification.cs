using Microsoft.EntityFrameworkCore;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
///     Single source of truth for classifying exceptions as handled
///     client errors (4xx) vs server errors (5xx). Used by
///     <c>ActivityExceptionExtensions.RecordExceptionOutcome</c> to decide
///     whether an exception should flip the OTel span status to ERROR, and
///     kept structurally aligned with the <c>catch</c>/switch arms in
///     <see cref="ExceptionMiddleware" />.
/// </summary>
/// <remarks>
///     When adding a new <c>catch</c> block or switch arm to
///     <see cref="ExceptionMiddleware" /> that maps to a 4xx status, also add
///     the exception type here so OTel spans record it as a client-error
///     outcome (event only, status Unset) instead of flagging it as a server
///     error. The <c>ExceptionClassificationTests</c> in the Api.Tests project
///     lock this in.
/// </remarks>
internal static class ExceptionClassification
{
    /// <summary>
    ///     Returns <c>true</c> if <paramref name="ex" /> is translated to a
    ///     4xx response by <see cref="ExceptionMiddleware" />.
    /// </summary>
    public static bool IsHandledClientException(System.Exception ex) => ex is
        ValidationException or
        NotFoundException or
        ForbiddenException or
        UnauthorizedException or
        ConflictException or
        BusinessRuleException or
        PreconditionException or
        RateLimitedException or
        DbUpdateConcurrencyException;

    /// <summary>
    ///     Returns the stable response-envelope <c>error.code</c> that
    ///     <see cref="ExceptionMiddleware" /> writes for <paramref name="ex" />.
    ///     Use this from per-function telemetry (e.g., terminal-outcome counters)
    ///     so the metric's <c>error_code</c> tag stays in lock-step with the
    ///     response body the client actually receives.
    /// </summary>
    /// <remarks>
    ///     Returns <c>null</c> for exception types that have no dedicated code:
    ///     the middleware answers those with <see cref="MiddlewareErrorCodes.InternalError"/>,
    ///     or rethrows an <see cref="OperationCanceledException"/> when the
    ///     invocation itself was cancelled. Callers that need to tag those paths
    ///     should layer their own domain-specific code on top.
    /// </remarks>
    public static string? MapToResponseErrorCode(System.Exception ex) => ex switch
    {
        BusinessRuleException brex => brex.ErrorCode,
        ConflictException cex => cex.ErrorCode,
        NotFoundException nfe => nfe.ErrorCode,
        PreconditionException pex => pex.ErrorCode,
        ValidationException vex => vex.ErrorCode,
        UnauthorizedException => MiddlewareErrorCodes.AuthRequired,
        ForbiddenException => MiddlewareErrorCodes.AuthForbidden,
        DbUpdateConcurrencyException => MiddlewareErrorCodes.DbConcurrencyConflict,
        ConfigurationException => MiddlewareErrorCodes.ConfigurationError,
        RateLimitedException rlex => RateLimitResponseHelper.ErrorCode(rlex),
        _ => null,
    };
}
