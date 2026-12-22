using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.Content;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>The code, client-facing message, details and extra headers of an error response.</summary>
internal readonly record struct ErrorBody(
    string Code,
    string Message,
    Dictionary<string, object>? Details = null,
    Dictionary<string, string>? Headers = null);

/// <summary>
/// Publishes the error response <see cref="ExceptionMiddleware"/> chose as the invocation result,
/// or the fixed fallback 500 body when that fails.
/// </summary>
/// <remarks>
/// Under the ASP.NET Core integration the response is the request's single
/// <c>HttpContext.Response</c>: whatever the function set on it is cleared first (see
/// <see cref="PendingHttpResponse"/>), and once its headers have been sent no error response can
/// replace it. It logs through the middleware's logger, so its entries keep that category.
/// </remarks>
internal sealed partial class ErrorResponsePublisher(ILogger logger, ISerializationFactory serializationFactory)
{
    /// <summary>
    /// Publishes <paramref name="body"/> with <paramref name="statusCode"/>, falling back to the
    /// fixed 500 body if building or writing it fails.
    /// </summary>
    /// <param name="context">The invocation.</param>
    /// <param name="httpRequest">The request to answer.</param>
    /// <param name="statusCode">The response status.</param>
    /// <param name="body">What the response says.</param>
    /// <param name="originalExceptionType">The type name of the exception being answered, for logs.</param>
    /// <returns>
    /// What was sent, with which status, and the write failure if there was one. When nothing was
    /// published (the response had already started, or the fallback failed too) the caller rethrows
    /// the original exception (fail closed).
    /// </returns>
    public async Task<ErrorResponseOutcome> PublishAsync(
        FunctionContext context,
        HttpRequestData httpRequest,
        HttpStatusCode statusCode,
        ErrorBody body,
        string originalExceptionType)
    {
        if (ResponseAlreadyStarted(context, originalExceptionType))
        {
            return ErrorResponseOutcome.NotPublished(PendingHttpResponse.StartedStatusCode(context), writeFailure: null);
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
                httpRequest, statusCode, error, serializationFactory, body.Headers, LogHeaderDropped);

            context.GetInvocationResult().Value = response;
            return ErrorResponseOutcome.Mapped(statusCode);
        }
        catch (System.Exception writeException)
        {
            // Log the failure with the original exception's type only: its message stays in the
            // original log entry and never reaches the client.
            LogErrorResponseWriteFailed(writeException, originalExceptionType);
            return await PublishFallbackAsync(context, httpRequest, traceId, originalExceptionType, writeException);
        }
    }

    /// <summary>
    /// Publishes the fixed 500 body. If that fails too, the outcome still carries
    /// <paramref name="writeFailure"/>, the reason the chosen response was not sent; the second
    /// failure is only logged.
    /// </summary>
    private async Task<ErrorResponseOutcome> PublishFallbackAsync(
        FunctionContext context,
        HttpRequestData httpRequest,
        string? traceId,
        string originalExceptionType,
        System.Exception writeFailure)
    {
        // A failed write that got as far as sending the headers has started the response.
        if (ResponseAlreadyStarted(context, originalExceptionType))
        {
            return ErrorResponseOutcome.NotPublished(PendingHttpResponse.StartedStatusCode(context), writeFailure);
        }

        try
        {
            // Drop what the failed attempt left: its status and headers. Under the ASP.NET Core
            // integration no body byte can be left, since the first one starts the response.
            PendingHttpResponse.Clear(context);
            var response = await ApiErrorResponseWriter.CreateFallbackResponseAsync(httpRequest, traceId);
            context.GetInvocationResult().Value = response;
            return ErrorResponseOutcome.Fallback(writeFailure);
        }
        catch (System.Exception fallbackException)
        {
            LogFallbackResponseFailed(fallbackException, originalExceptionType);
            return ErrorResponseOutcome.NotPublished(PendingHttpResponse.StartedStatusCode(context), writeFailure);
        }
    }

    private bool ResponseAlreadyStarted(FunctionContext context, string originalExceptionType)
    {
        if (!PendingHttpResponse.HasStarted(context))
        {
            return false;
        }

        LogResponseAlreadyStarted(context.FunctionDefinition.Name, originalExceptionType);
        return true;
    }

    private void LogHeaderDropped(HeaderRejection rejection) =>
        LogErrorResponseHeaderDropped(rejection.HeaderName, rejection.Reason, rejection.ExceptionType ?? string.Empty);

    [LoggerMessage(EventId = 5010, Level = LogLevel.Error,
        Message = "Failed to write the error response for {ExceptionType}; sending the fallback 500 body")]
    private partial void LogErrorResponseWriteFailed(System.Exception ex, string exceptionType);

    [LoggerMessage(EventId = 5011, Level = LogLevel.Error,
        Message = "Failed to write the fallback error response for {ExceptionType}; rethrowing to the host")]
    private partial void LogFallbackResponseFailed(System.Exception ex, string exceptionType);

    [LoggerMessage(EventId = 5012, Level = LogLevel.Warning,
        Message = "Dropped header {HeaderName} from an error response: {Reason} {ExceptionType}")]
    private partial void LogErrorResponseHeaderDropped(string headerName, HeaderRejectionReason reason, string exceptionType);

    [LoggerMessage(EventId = 5014, Level = LogLevel.Error,
        Message = "The response of {FunctionName} had already started, so no error response can be written for {ExceptionType}; rethrowing to the host")]
    private partial void LogResponseAlreadyStarted(string functionName, string exceptionType);
}
