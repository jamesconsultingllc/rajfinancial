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
/// poison the message), when neither the error response nor the fallback 500 body could be
/// written, and when the invocation itself was cancelled. An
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
            throw; // The invocation itself was cancelled: let the cancellation propagate to the host
        }
        catch (System.Exception ex)
        {
            // Classify the Functions Invoke span centrally so per-function
            // code doesn't need to tag it. Service-level activities were
            // already classified by their own exception handlers and have
            // been disposed by the time execution reaches this middleware.
            invocationActivity?.RecordExceptionOutcome(ex);

            var exceptionType = ex.GetType().Name;
            var statusCode = (int)MapStatusCode(ex);
            activity?.SetTag(MiddlewareTelemetry.ExceptionTypeTag, exceptionType);
            activity?.SetTag(MiddlewareTelemetry.HttpStatusCodeTag, statusCode);
            MiddlewareTelemetry.RecordException(MiddlewareName, exceptionType, statusCode);

            var body = DescribeAndLog(context, ex);
            if (!await TryWriteErrorResponseAsync(context, (HttpStatusCode)statusCode, body, ex))
            {
                // No response was published (non-HTTP trigger, or every write failed). Rethrow the
                // original exception with its stack so the host fails the invocation rather than
                // reporting success.
                throw;
            }
        }
        finally
        {
            sw.Stop();
            MiddlewareTelemetry.RecordDuration(MiddlewareName, sw.Elapsed.TotalMilliseconds);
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
                LogResourceNotFound(nfe, nfe.Message);
                return new ErrorBody(nfe.ErrorCode, nfe.Message);
            case ValidationException vex:
                LogValidationFailed(vex, vex.Message);
                return new ErrorBody(MiddlewareErrorCodes.ValidationFailed, vex.Message, vex.Errors);
            case UnauthorizedException uex:
                // 401 and 403 never say why access was refused.
                LogUnauthorized(uex, uex.Message);
                return new ErrorBody(MiddlewareErrorCodes.AuthRequired, ClientErrorMessages.AuthRequired);
            case ForbiddenException fex:
                LogForbidden(fex, fex.Message);
                return new ErrorBody(MiddlewareErrorCodes.AuthForbidden, ClientErrorMessages.AuthForbidden);
            case ConflictException cex:
                LogConflict(cex, cex.ErrorCode, cex.Message);
                return new ErrorBody(cex.ErrorCode, cex.Message);
            case DbUpdateConcurrencyException dbex:
                // EF-level optimistic concurrency failure. Translate centrally
                // so every service that writes via DbContext benefits without
                // per-service boilerplate. Clients should reload and retry.
                LogDbConcurrency(dbex, dbex.Message);
                return new ErrorBody(MiddlewareErrorCodes.DbConcurrencyConflict, ClientErrorMessages.DbConcurrencyConflict);
            case BusinessRuleException brex:
                LogBusinessRuleViolation(brex, brex.ErrorCode, brex.Message);
                return new ErrorBody(brex.ErrorCode, brex.Message);
            case RateLimitedException rlex:
                LogRateLimited(rlex, rlex.Window.ToString(), rlex.StoreUnavailable, RateLimitResponseHelper.RetryAfterSeconds(rlex));
                return new ErrorBody(
                    RateLimitResponseHelper.ErrorCode(rlex),
                    rlex.Message,
                    Headers: RateLimitResponseHelper.BuildHeaders(rlex));
            case ConfigurationException confex:
                LogConfigurationError(confex, confex.Message);
                return new ErrorBody(MiddlewareErrorCodes.ConfigurationError, ClientErrorMessages.ConfigurationError);
            default:
                LogUnhandledException(ex, context.FunctionDefinition.Name, ex.Message);
                return new ErrorBody(MiddlewareErrorCodes.InternalError, ClientErrorMessages.InternalError);
        }
    }

    /// <summary>
    /// Publishes the error response as the invocation result. If building or writing it fails,
    /// publishes the fixed fallback 500 body instead.
    /// </summary>
    /// <returns>
    /// <c>false</c> when nothing was published: the invocation has no HTTP request, or the fallback
    /// failed too. The caller then rethrows the original exception (fail closed).
    /// </returns>
    private async Task<bool> TryWriteErrorResponseAsync(
        FunctionContext context,
        HttpStatusCode statusCode,
        ErrorBody body,
        System.Exception original)
    {
        HttpRequestData? httpRequest = null;
        string? traceId = null;
        try
        {
            httpRequest = await context.GetHttpRequestDataAsync();
            if (httpRequest is null)
            {
                return false; // Non-HTTP trigger: the host must see the failure.
            }

            traceId = context.TraceContext.TraceParent;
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

        return httpRequest is not null && await TryWriteFallbackResponseAsync(context, httpRequest, traceId, original);
    }

    private async Task<bool> TryWriteFallbackResponseAsync(
        FunctionContext context,
        HttpRequestData httpRequest,
        string? traceId,
        System.Exception original)
    {
        try
        {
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
}
