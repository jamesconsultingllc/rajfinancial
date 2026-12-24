using System.Diagnostics;
using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Global exception handling middleware that catches and formats all unhandled exceptions.
/// </summary>
/// <remarks>
/// <para>
/// This middleware implements the following OWASP security requirements:
/// <list type="bullet">
///   <item>A10:2025 - Mishandling Exceptional Conditions: Never leaks stack traces, and fails closed
///   when no error response can be written</item>
///   <item>A09:2025 - Security Logging: Logs all errors with correlation IDs</item>
/// </list>
/// </para>
/// <para>
/// <b>What the client receives:</b> 401, 403 and 500 bodies, and the 409 for a database
/// concurrency conflict, carry fixed messages from <see cref="ClientErrorMessages"/>. 400, 404,
/// 412, 422, 428, 429, 503 (rate-limit store unavailable) and other 409 bodies carry the domain exception's
/// message, which is client-facing by contract (see <see cref="ClientErrorMessages"/>).
/// </para>
/// <para>
/// <b>When no response is written</b> the original exception is rethrown with its stack, so the
/// host fails the invocation: for a non-HTTP trigger (queue, timer: the host can then retry or
/// poison the message), when the ASP.NET Core response had already started, when neither the
/// error response nor the fallback 500 body could be written, and when the invocation itself was
/// cancelled. Before it writes, the middleware clears whatever the function left on the response
/// (see <see cref="PendingHttpResponse"/>). An
/// <see cref="OperationCanceledException"/> raised while the invocation's token is not cancelled
/// (for example an <c>HttpClient</c> timeout) is a server error and gets the generic 500 body.
/// </para>
/// <para>
/// <b>Extension Points:</b>
/// <list type="bullet">
///   <item>Add custom exception types with specific HTTP status codes</item>
///   <item>Add integration with external error tracking (e.g., Application Insights)</item>
/// </list>
/// </para>
/// </remarks>
public partial class ExceptionMiddleware(
    ILogger<ExceptionMiddleware> logger,
    ISerializationFactory serializationFactory)
    : IFunctionsWorkerMiddleware
{
    private const string MiddlewareName = "ExceptionMiddleware";

    private readonly ErrorResponsePublisher publisher = new(logger, serializationFactory);

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        // Capture the outer invocation span BEFORE starting our own activity, so
        // RecordExceptionOutcome below classifies the Functions Invoke span
        // (not this middleware's span, which would become Activity.Current).
        var invocationActivity = Activity.Current;

        using var activity = MiddlewareTelemetry.StartActivity(MiddlewareTelemetry.ActivityException);
        activity?.SetTag(MiddlewareTelemetry.MiddlewareNameTag, MiddlewareName);
        activity?.SetTag(MiddlewareTelemetry.CodeFunctionTag, context.FunctionDefinition.Name);

        var sw = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        catch (System.Exception ex)
        {
            // Read once: the token can be cancelled while the exception is handled, and every
            // decision below must agree on whether this invocation was cancelled.
            var invocationCancelled = context.CancellationToken.IsCancellationRequested;
            if (ex is OperationCanceledException && invocationCancelled)
            {
                // The invocation itself was cancelled (client disconnect, host shutdown): not an
                // error, but still counted so cancellations stay visible.
                activity?.SetTag(MiddlewareTelemetry.OutcomeTag, MiddlewareTelemetry.OutcomeCancelled);
                MiddlewareTelemetry.RecordException(
                    MiddlewareName, ex.GetType().Name, statusCode: null, MiddlewareTelemetry.OutcomeCancelled);
                LogInvocationCancelled(context.FunctionDefinition.Name);
                throw;
            }

            if (!await HandleExceptionAsync(context, ex, invocationCancelled, invocationActivity, activity))
            {
                // No response was published (non-HTTP trigger, a response that had already started,
                // or every write failed). Rethrow the original exception with its stack so the host
                // fails the invocation rather than reporting success.
                throw;
            }
        }
        finally
        {
            sw.Stop();
            MiddlewareTelemetry.RecordDuration(MiddlewareName, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>
    /// Logs <paramref name="ex"/>, publishes the error response, and records the exception on the
    /// spans and metrics.
    /// </summary>
    /// <remarks>
    /// The metric and the status are recorded after publishing, once per exception, so they carry
    /// what was sent rather than what was intended. They are recorded even when logging or
    /// publishing throws.
    /// </remarks>
    /// <returns><c>false</c> when nothing was published and the caller must rethrow.</returns>
    private async Task<bool> HandleExceptionAsync(
        FunctionContext context,
        System.Exception ex,
        bool invocationCancelled,
        Activity? invocationActivity,
        Activity? activity)
    {
        // Classify the Functions Invoke span centrally so per-function
        // code doesn't need to tag it. Service-level activities were
        // already classified by their own exception handlers and have
        // been disposed by the time execution reaches this middleware.
        // An OperationCanceledException reaching this point is not a
        // cancellation of the invocation, so it is recorded as a server error.
        // The token is a snapshot of the flag read once in Invoke, not the live one.
        invocationActivity?.RecordExceptionOutcome(ex, callerToken: new CancellationToken(invocationCancelled));

        var httpRequest = await TryGetHttpRequestAsync(context, ex);
        var exceptionType = ex.GetType().Name;

        // Stays null when no response is due: a queue or timer invocation has no HTTP status.
        ErrorResponseOutcome? outcome = null;
        try
        {
            var body = DescribeAndLog(context, ex, invocationCancelled);
            if (httpRequest is not null)
            {
                outcome = await publisher.PublishAsync(context, httpRequest, MapStatusCode(ex), body, exceptionType);
            }

            return outcome is { IsPublished: true };
        }
        catch (System.Exception publishException)
        {
            // Not a failed write, which the publisher handles: a logger that throws, for example.
            // This exception propagates, so the host answers and the status is not known here.
            outcome = ErrorResponseOutcome.NotPublished(startedStatusCode: null, publishException);
            throw;
        }
        finally
        {
            RecordOutcome(exceptionType, outcome, invocationActivity, activity);
        }
    }

    private static void RecordOutcome(
        string exceptionType,
        ErrorResponseOutcome? outcome,
        Activity? invocationActivity,
        Activity? activity)
    {
        activity?.SetTag(MiddlewareTelemetry.ExceptionTypeTag, exceptionType);
        if (outcome?.StatusCode is { } status)
        {
            activity?.SetTag(MiddlewareTelemetry.HttpStatusCodeTag, status);
        }

        MiddlewareTelemetry.RecordException(MiddlewareName, exceptionType, outcome?.StatusCode);

        if (outcome is { IsFailure: true } failed)
        {
            // Not getting the chosen response to the client is a server failure, even for a 4xx.
            invocationActivity?.RecordErrorResponseFailure(failed.WriteFailure);
        }
    }

    /// <summary>
    /// Returns the invocation's HTTP request, or <c>null</c> for a non-HTTP trigger or when the
    /// request cannot be read (logged).
    /// </summary>
    private async Task<HttpRequestData?> TryGetHttpRequestAsync(FunctionContext context, System.Exception original)
    {
        try
        {
            return await context.GetHttpRequestDataAsync();
        }
        catch (System.Exception requestException)
        {
            LogHttpRequestUnavailable(requestException, context.FunctionDefinition.Name, original.GetType().Name);
            return null;
        }
    }

    private static HttpStatusCode MapStatusCode(System.Exception ex) => ex switch
    {
        NotFoundException => HttpStatusCode.NotFound,
        ValidationException => HttpStatusCode.BadRequest,
        UnauthorizedException => HttpStatusCode.Unauthorized,
        ForbiddenException => HttpStatusCode.Forbidden,
        ConflictException or DbUpdateConcurrencyException => HttpStatusCode.Conflict,
        BusinessRuleException => HttpStatusCode.UnprocessableEntity,
        PreconditionException { IsMissing: true } => HttpStatusCode.PreconditionRequired,
        PreconditionException => HttpStatusCode.PreconditionFailed,
        RateLimitedException { StoreUnavailable: true } => HttpStatusCode.ServiceUnavailable,
        RateLimitedException => HttpStatusCode.TooManyRequests,
        _ => HttpStatusCode.InternalServerError,
    };

    /// <summary>
    /// Logs <paramref name="ex"/> and describes the body the client receives for it.
    /// </summary>
    /// <remarks>
    /// The status code comes from <see cref="MapStatusCode"/>, called once by
    /// <see cref="HandleExceptionAsync"/>. This switch owns logging, the error code and the
    /// client-facing message only. The log gets codes, never the exception's message: a domain
    /// message can quote user input (a slug, a name). It reaches the client only where it is
    /// client-facing by contract.
    /// </remarks>
    private ErrorBody DescribeAndLog(FunctionContext context, System.Exception ex, bool invocationCancelled)
    {
        var function = context.FunctionDefinition.Name;
        var invocation = context.InvocationId;
        switch (ex)
        {
            case NotFoundException nfe:
                LogResourceNotFound(nfe, nfe.ErrorCode, ExceptionLogFields.ResourceIds(nfe), function, invocation);
                return new ErrorBody(nfe.ErrorCode, nfe.Message);
            case ValidationException vex:
                LogValidationFailed(
                    vex, vex.LogCode ?? vex.ErrorCode, ExceptionLogFields.FieldNames(vex),
                    ExceptionLogFields.LineNumber(vex), ExceptionLogFields.BytePosition(vex), function, invocation);
                return new ErrorBody(vex.ErrorCode, vex.Message, vex.Errors);
            case UnauthorizedException uex:
                // 401 and 403 never say why access was refused.
                LogUnauthorized(uex, MiddlewareErrorCodes.AuthRequired, function, invocation);
                return new ErrorBody(MiddlewareErrorCodes.AuthRequired, ClientErrorMessages.AuthRequired);
            case ForbiddenException fex:
                LogForbidden(fex, MiddlewareErrorCodes.AuthForbidden, function, invocation);
                return new ErrorBody(MiddlewareErrorCodes.AuthForbidden, ClientErrorMessages.AuthForbidden);
            case ConflictException cex:
                LogConflict(cex, cex.ErrorCode, function, invocation);
                return new ErrorBody(cex.ErrorCode, cex.Message);
            case DbUpdateConcurrencyException dbex:
                // EF-level optimistic concurrency failure. Translate centrally
                // so every service that writes via DbContext benefits without
                // per-service boilerplate. Clients should reload and retry.
                LogDbConcurrency(dbex, MiddlewareErrorCodes.DbConcurrencyConflict, function, invocation);
                return new ErrorBody(MiddlewareErrorCodes.DbConcurrencyConflict, ClientErrorMessages.DbConcurrencyConflict);
            case BusinessRuleException brex:
                LogBusinessRuleViolation(brex, brex.ErrorCode, function, invocation);
                return new ErrorBody(brex.ErrorCode, brex.ClientMessage);
            case PreconditionException pex:
                LogPreconditionNotMet(pex, pex.ErrorCode, function, invocation);
                return new ErrorBody(pex.ErrorCode, pex.Message);
            case RateLimitedException rlex:
                LogRateLimited(rlex, rlex.Window.ToString(), rlex.StoreUnavailable,
                    RateLimitResponseHelper.RetryAfterSeconds(rlex), function, invocation);
                return new ErrorBody(
                    RateLimitResponseHelper.ErrorCode(rlex),
                    rlex.Message,
                    Headers: RateLimitResponseHelper.BuildHeaders(rlex));
            case ConfigurationException confex:
                LogConfigurationError(confex, MiddlewareErrorCodes.ConfigurationError, function, invocation);
                return new ErrorBody(MiddlewareErrorCodes.ConfigurationError, ClientErrorMessages.ConfigurationError);
            default:
                LogUnhandled(context, ex, invocationCancelled);
                return new ErrorBody(MiddlewareErrorCodes.InternalError, ClientErrorMessages.InternalError);
        }
    }

    /// <summary>
    /// Logs an unhandled exception: as an error, or as a warning when the invocation was cancelled
    /// and the exception is most likely a consequence of that (for example a closed connection).
    /// </summary>
    private void LogUnhandled(FunctionContext context, System.Exception ex, bool invocationCancelled)
    {
        var errorType = ex.GetType().FullName;
        if (invocationCancelled)
        {
            LogUnhandledExceptionAfterCancellation(
                ex, context.FunctionDefinition.Name, errorType, context.InvocationId);
        }
        else
        {
            LogUnhandledException(ex, context.FunctionDefinition.Name, errorType, context.InvocationId);
        }
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning, Message = "Resource not found: {Code} resource={ResourceId} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogResourceNotFound(
        System.Exception ex, string code, string? resourceId, string functionName, string invocationId);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning,
        Message = "Validation failed: {Code} fields={Fields} line={LineNumber} byte={BytePosition} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogValidationFailed(
        System.Exception ex, string code, string fields, long? lineNumber, long? bytePosition,
        string functionName, string invocationId);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Unauthorized: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogUnauthorized(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Warning, Message = "Forbidden: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogForbidden(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5005, Level = LogLevel.Warning, Message = "Conflict: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogConflict(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5090, Level = LogLevel.Warning, Message = "Concurrent update conflict: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogDbConcurrency(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5006, Level = LogLevel.Warning, Message = "Business rule violation: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogBusinessRuleViolation(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5017, Level = LogLevel.Warning,
        Message = "Precondition not met: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogPreconditionNotMet(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5007, Level = LogLevel.Error, Message = "Configuration error: {Code} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogConfigurationError(
        System.Exception ex, string code, string functionName, string invocationId);

    [LoggerMessage(EventId = 5008, Level = LogLevel.Error,
        Message = "Unhandled exception in {FunctionName}: {ErrorType} (invocation {InvocationId})")]
    private partial void LogUnhandledException(
        System.Exception ex, string functionName, string? errorType, string invocationId);

    [LoggerMessage(EventId = 5009, Level = LogLevel.Warning,
        Message = "Rate limit triggered: window={Window} storeUnavailable={StoreUnavailable} retryAfterSeconds={RetryAfterSeconds} in {FunctionName} (invocation {InvocationId})")]
    private partial void LogRateLimited(
        System.Exception ex, string window, bool storeUnavailable, int retryAfterSeconds, string functionName, string invocationId);

    [LoggerMessage(EventId = 5013, Level = LogLevel.Error,
        Message = "Could not read the HTTP request of {FunctionName} to answer {ExceptionType}; rethrowing to the host")]
    private partial void LogHttpRequestUnavailable(System.Exception ex, string functionName, string exceptionType);

    [LoggerMessage(EventId = 5015, Level = LogLevel.Debug, Message = "Invocation of {FunctionName} was cancelled")]
    private partial void LogInvocationCancelled(string functionName);

    [LoggerMessage(EventId = 5016, Level = LogLevel.Warning,
        Message = "Unhandled exception in {FunctionName} after the invocation was cancelled: {ErrorType} (invocation {InvocationId})")]
    private partial void LogUnhandledExceptionAfterCancellation(
        System.Exception ex, string functionName, string? errorType, string invocationId);
}
