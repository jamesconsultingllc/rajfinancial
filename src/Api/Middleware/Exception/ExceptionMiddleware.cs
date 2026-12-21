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
/// <b>What the client receives:</b> 401, 403 and 5xx bodies carry fixed messages from
/// <see cref="ClientErrorMessages"/>. 400, 404, 409, 422, 429 and 503 bodies carry the domain
/// exception's message, which is client-facing by contract (see <see cref="ClientErrorMessages"/>).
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
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // The invocation itself was cancelled (client disconnect, host shutdown): not an error.
            activity?.SetTag(MiddlewareTelemetry.OutcomeTag, MiddlewareTelemetry.OutcomeCancelled);
            LogInvocationCancelled(context.FunctionDefinition.Name);
            throw;
        }
        catch (System.Exception ex)
        {
            if (!await HandleExceptionAsync(context, ex, invocationActivity, activity))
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
    /// Records <paramref name="ex"/> on the spans and metrics, logs it, and publishes the error
    /// response.
    /// </summary>
    /// <returns><c>false</c> when nothing was published and the caller must rethrow.</returns>
    private async Task<bool> HandleExceptionAsync(
        FunctionContext context,
        System.Exception ex,
        Activity? invocationActivity,
        Activity? activity)
    {
        // Classify the Functions Invoke span centrally so per-function
        // code doesn't need to tag it. Service-level activities were
        // already classified by their own exception handlers and have
        // been disposed by the time execution reaches this middleware.
        // An OperationCanceledException reaching this point is not a
        // cancellation of the invocation, so it is recorded as a server error.
        invocationActivity?.RecordExceptionOutcome(ex, context.CancellationToken.IsCancellationRequested);

        var httpRequest = await TryGetHttpRequestAsync(context, ex);
        var statusCode = MapStatusCode(ex);
        var exceptionType = ex.GetType().Name;

        // A queue or timer invocation has no HTTP status to report.
        int? reportedStatus = httpRequest is null ? null : (int)statusCode;
        activity?.SetTag(MiddlewareTelemetry.ExceptionTypeTag, exceptionType);
        if (reportedStatus is { } status)
        {
            activity?.SetTag(MiddlewareTelemetry.HttpStatusCodeTag, status);
        }

        MiddlewareTelemetry.RecordException(MiddlewareName, exceptionType, reportedStatus);

        var body = DescribeAndLog(context, ex);
        return httpRequest is not null && await TryWriteErrorResponseAsync(context, httpRequest, statusCode, body, ex);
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
        RateLimitedException { StoreUnavailable: true } => HttpStatusCode.ServiceUnavailable,
        RateLimitedException => HttpStatusCode.TooManyRequests,
        _ => HttpStatusCode.InternalServerError,
    };

    /// <summary>The code, client-facing message, details and extra headers of an error response.</summary>
    private readonly record struct ErrorBody(
        string Code,
        string Message,
        Dictionary<string, object>? Details = null,
        Dictionary<string, string>? Headers = null);

    /// <summary>
    /// Logs <paramref name="ex"/> and describes the body the client receives for it.
    /// </summary>
    /// <remarks>
    /// The status code is resolved once by <see cref="Invoke"/> via <see cref="MapStatusCode"/>
    /// (single source of truth, also used to tag the exception metric). This switch owns logging,
    /// the error code and the client-facing message only. The exception's own message is always
    /// logged; it reaches the client only where it is client-facing by contract.
    /// </remarks>
    private ErrorBody DescribeAndLog(FunctionContext context, System.Exception ex)
    {
        switch (ex)
        {
            case NotFoundException nfe:
                LogResourceNotFound(nfe, LogText.Sanitize(nfe.Message));
                return new ErrorBody(nfe.ErrorCode, nfe.Message);
            case ValidationException vex:
                LogValidationFailed(vex, LogText.Sanitize(vex.Message));
                return new ErrorBody(MiddlewareErrorCodes.ValidationFailed, vex.Message, vex.Errors);
            case UnauthorizedException uex:
                // 401 and 403 never say why access was refused.
                LogUnauthorized(uex, LogText.Sanitize(uex.Message));
                return new ErrorBody(MiddlewareErrorCodes.AuthRequired, ClientErrorMessages.AuthRequired);
            case ForbiddenException fex:
                LogForbidden(fex, LogText.Sanitize(fex.Message));
                return new ErrorBody(MiddlewareErrorCodes.AuthForbidden, ClientErrorMessages.AuthForbidden);
            case ConflictException cex:
                LogConflict(cex, cex.ErrorCode, LogText.Sanitize(cex.Message));
                return new ErrorBody(cex.ErrorCode, cex.Message);
            case DbUpdateConcurrencyException dbex:
                // EF-level optimistic concurrency failure. Translate centrally
                // so every service that writes via DbContext benefits without
                // per-service boilerplate. Clients should reload and retry.
                LogDbConcurrency(dbex, LogText.Sanitize(dbex.Message));
                return new ErrorBody(MiddlewareErrorCodes.DbConcurrencyConflict, ClientErrorMessages.DbConcurrencyConflict);
            case BusinessRuleException brex:
                LogBusinessRuleViolation(brex, brex.ErrorCode, LogText.Sanitize(brex.Message));
                return new ErrorBody(brex.ErrorCode, brex.Message);
            case RateLimitedException rlex:
                LogRateLimited(rlex, rlex.Window.ToString(), rlex.StoreUnavailable, RateLimitResponseHelper.RetryAfterSeconds(rlex));
                return new ErrorBody(
                    RateLimitResponseHelper.ErrorCode(rlex),
                    rlex.Message,
                    Headers: RateLimitResponseHelper.BuildHeaders(rlex));
            case ConfigurationException confex:
                LogConfigurationError(confex, LogText.Sanitize(confex.Message));
                return new ErrorBody(MiddlewareErrorCodes.ConfigurationError, ClientErrorMessages.ConfigurationError);
            default:
                LogUnhandled(context, ex);
                return new ErrorBody(MiddlewareErrorCodes.InternalError, ClientErrorMessages.InternalError);
        }
    }

    /// <summary>
    /// Logs an unhandled exception: as an error, or as a warning when the invocation was cancelled
    /// and the exception is most likely a consequence of that (for example a closed connection).
    /// </summary>
    private void LogUnhandled(FunctionContext context, System.Exception ex)
    {
        if (context.CancellationToken.IsCancellationRequested)
        {
            LogUnhandledExceptionAfterCancellation(ex, context.FunctionDefinition.Name, LogText.Sanitize(ex.Message));
        }
        else
        {
            LogUnhandledException(ex, context.FunctionDefinition.Name, LogText.Sanitize(ex.Message));
        }
    }

    /// <summary>
    /// Publishes the error response as the invocation result. If building or writing it fails,
    /// publishes the fixed fallback 500 body instead.
    /// </summary>
    /// <remarks>
    /// Under the ASP.NET Core integration the response is the request's single
    /// <c>HttpContext.Response</c>: whatever the function set on it is cleared first, and if its
    /// headers have already been sent no error response can replace it.
    /// </remarks>
    /// <returns>
    /// <c>false</c> when nothing was published: the response had already started, or the fallback
    /// failed too. The caller then rethrows the original exception (fail closed).
    /// </returns>
    private async Task<bool> TryWriteErrorResponseAsync(
        FunctionContext context,
        HttpRequestData httpRequest,
        HttpStatusCode statusCode,
        ErrorBody body,
        System.Exception original)
    {
        if (ResponseAlreadyStarted(context, original))
        {
            return false;
        }

        var traceId = context.TraceContext.TraceParent;
        try
        {
            PendingHttpResponse.Clear(context);
            var error = new ApiErrorResponse
            {
                Code = body.Code,
                Message = body.Message,
                Details = body.Details,
                TraceId = traceId
            };

            // Error bodies are always JSON, even when the request negotiated MemoryPack:
            // ApiErrorResponse has no MemoryPack formatter (see ApiErrorResponseWriter).
            var response = await ApiErrorResponseWriter.CreateResponseAsync(
                httpRequest, statusCode, error, serializationFactory, body.Headers, LogErrorResponseHeaderDropped);

            context.GetInvocationResult().Value = response;
            return true;
        }
        catch (System.Exception writeException)
        {
            // Log the failure with the original exception's type only: its message stays in the
            // original log entry and never reaches the client.
            LogErrorResponseWriteFailed(writeException, original.GetType().Name);
        }

        return await TryWriteFallbackResponseAsync(context, httpRequest, traceId, original);
    }

    private async Task<bool> TryWriteFallbackResponseAsync(
        FunctionContext context,
        HttpRequestData httpRequest,
        string? traceId,
        System.Exception original)
    {
        if (ResponseAlreadyStarted(context, original))
        {
            return false;
        }

        try
        {
            // Drop what the failed attempt left (its status, headers, a partial body).
            PendingHttpResponse.Clear(context);
            var response = await ApiErrorResponseWriter.CreateFallbackResponseAsync(httpRequest, traceId);
            context.GetInvocationResult().Value = response;
            return true;
        }
        catch (System.Exception fallbackException)
        {
            LogFallbackResponseFailed(fallbackException, original.GetType().Name);
            return false;
        }
    }

    private bool ResponseAlreadyStarted(FunctionContext context, System.Exception original)
    {
        if (!PendingHttpResponse.HasStarted(context))
        {
            return false;
        }

        LogResponseAlreadyStarted(context.FunctionDefinition.Name, original.GetType().Name);
        return true;
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning, Message = "Resource not found: {Message}")]
    private partial void LogResourceNotFound(System.Exception ex, string message);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning, Message = "Validation failed: {Message}")]
    private partial void LogValidationFailed(System.Exception ex, string message);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Unauthorized: {Message}")]
    private partial void LogUnauthorized(System.Exception ex, string message);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Warning, Message = "Forbidden: {Message}")]
    private partial void LogForbidden(System.Exception ex, string message);

    [LoggerMessage(EventId = 5005, Level = LogLevel.Warning, Message = "Conflict: {Code} - {Message}")]
    private partial void LogConflict(System.Exception ex, string code, string message);

    [LoggerMessage(EventId = 5090, Level = LogLevel.Warning, Message = "Concurrent update conflict: {Message}")]
    private partial void LogDbConcurrency(System.Exception ex, string message);

    [LoggerMessage(EventId = 5006, Level = LogLevel.Warning, Message = "Business rule violation: {Code} - {Message}")]
    private partial void LogBusinessRuleViolation(System.Exception ex, string code, string message);

    [LoggerMessage(EventId = 5007, Level = LogLevel.Error, Message = "Configuration error: {Message}")]
    private partial void LogConfigurationError(System.Exception ex, string message);

    [LoggerMessage(EventId = 5008, Level = LogLevel.Error, Message = "Unhandled exception in {FunctionName}: {Message}")]
    private partial void LogUnhandledException(System.Exception ex, string functionName, string message);

    [LoggerMessage(EventId = 5009, Level = LogLevel.Warning,
        Message = "Rate limit triggered: window={Window} storeUnavailable={StoreUnavailable} retryAfterSeconds={RetryAfterSeconds}")]
    private partial void LogRateLimited(System.Exception ex, string window, bool storeUnavailable, int retryAfterSeconds);

    [LoggerMessage(EventId = 5010, Level = LogLevel.Error,
        Message = "Failed to write the error response for {ExceptionType}; sending the fallback 500 body")]
    private partial void LogErrorResponseWriteFailed(System.Exception ex, string exceptionType);

    [LoggerMessage(EventId = 5011, Level = LogLevel.Error,
        Message = "Failed to write the fallback error response for {ExceptionType}; rethrowing to the host")]
    private partial void LogFallbackResponseFailed(System.Exception ex, string exceptionType);

    [LoggerMessage(EventId = 5012, Level = LogLevel.Warning,
        Message = "Dropped invalid header {HeaderName} from an error response")]
    private partial void LogErrorResponseHeaderDropped(string headerName);

    [LoggerMessage(EventId = 5013, Level = LogLevel.Error,
        Message = "Could not read the HTTP request of {FunctionName} to answer {ExceptionType}; rethrowing to the host")]
    private partial void LogHttpRequestUnavailable(System.Exception ex, string functionName, string exceptionType);

    [LoggerMessage(EventId = 5014, Level = LogLevel.Error,
        Message = "The response of {FunctionName} had already started, so no error response can be written for {ExceptionType}; rethrowing to the host")]
    private partial void LogResponseAlreadyStarted(string functionName, string exceptionType);

    [LoggerMessage(EventId = 5015, Level = LogLevel.Debug, Message = "Invocation of {FunctionName} was cancelled")]
    private partial void LogInvocationCancelled(string functionName);

    [LoggerMessage(EventId = 5016, Level = LogLevel.Warning,
        Message = "Unhandled exception in {FunctionName} after the invocation was cancelled: {Message}")]
    private partial void LogUnhandledExceptionAfterCancellation(System.Exception ex, string functionName, string message);
}
