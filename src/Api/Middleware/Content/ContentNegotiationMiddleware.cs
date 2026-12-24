using System.Diagnostics;
using System.Net.Mime;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace RajFinancial.Api.Middleware.Content;

/// <summary>
/// Middleware that handles content negotiation between JSON and MemoryPack.
/// </summary>
/// <remarks>
/// <para>
/// This middleware provides dual serialization support:
/// <list type="bullet">
///   <item><b>Development</b>: Uses JSON for easy debugging, unless the developer opts in with
///   <c>Serialization:PreferMemoryPackInDevelopment</c> (see <see cref="SerializationFactory"/>). An unset or
///   unrecognised environment is not Development</item>
///   <item><b>Production</b>: Uses MemoryPack for 7-8x faster serialization and 60% smaller payloads</item>
/// </list>
/// </para>
/// <para>
/// The middleware:
/// <list type="number">
///   <item>Reads the request body and stores it in context for later deserialization</item>
///   <item>Determines the response content type based on Accept header and environment</item>
/// </list>
/// </para>
/// <para>
/// <b>Usage in Functions:</b>
/// <code>
/// // Get request body
/// var request = await context.DeserializeBodyAsync&lt;CreateAssetRequest&gt;();
/// 
/// // Create response with content negotiation
/// return await context.CreateSerializedResponseAsync(req, HttpStatusCode.OK, data);
/// </code>
/// </para>
/// </remarks>
public partial class ContentNegotiationMiddleware(
    ILogger<ContentNegotiationMiddleware> logger,
    ISerializationFactory serializationFactory)
    : IFunctionsWorkerMiddleware
{
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        using var activity = MiddlewareTelemetry.StartActivity(MiddlewareTelemetry.ActivityContentNegotiation);
        activity?.SetTag(MiddlewareTelemetry.MiddlewareNameTag, nameof(ContentNegotiationMiddleware));
        activity?.SetTag(MiddlewareTelemetry.CodeFunctionTag, context.FunctionDefinition.Name);

        var sw = Stopwatch.StartNew();
        try
        {
            var httpRequest = await context.GetHttpRequestDataAsync();

            var (acceptHeader, contentTypeHeader) = ReadContentHeaders(httpRequest);
            var requestFormat = MiddlewareTelemetry.ContentTypeLabel(contentTypeHeader);

            if (httpRequest != null)
            {
                // Only the multipart parser needs the boundary; it reads the original headers.
                var capturedType = requestFormat == MediaTypeNames.Multipart.FormData ? requestFormat : contentTypeHeader;
                await CaptureRequestBodyAsync(httpRequest, context, capturedType);
            }

            var responseContentType = serializationFactory.GetPreferredContentType(acceptHeader);
            context.Items[FunctionContextKeys.ResponseContentType] = responseContentType;

            activity?.SetTag(MiddlewareTelemetry.RequestContentTypeTag, requestFormat);
            LogContentNegotiation(requestFormat, responseContentType);

            await next(context);
        }
        catch (System.Exception ex)
        {
            MiddlewareTelemetry.RecordException(nameof(ContentNegotiationMiddleware), ex.GetType().Name, 0);
            throw;
        }
        finally
        {
            // Functions that only support JSON may override the preferred format.
            if (context.Items.TryGetValue(FunctionContextKeys.ResponseContentType, out var effectiveType))
                activity?.SetTag(MiddlewareTelemetry.ResponseContentTypeTag, effectiveType);
            sw.Stop();
            MiddlewareTelemetry.RecordDuration(nameof(ContentNegotiationMiddleware), sw.Elapsed.TotalMilliseconds);
        }
    }

    private static (string? Accept, string? ContentType) ReadContentHeaders(HttpRequestData? httpRequest)
    {
        if (httpRequest is null)
        {
            return (null, null);
        }

        string? accept = null;
        string? contentType = null;

        if (httpRequest.Headers.TryGetValues(HeaderNames.Accept, out var acceptValues))
        {
            accept = acceptValues.FirstOrDefault();
        }

        if (httpRequest.Headers.TryGetValues(HttpHeaderNames.ContentType, out var contentTypeValues))
        {
            contentType = contentTypeValues.FirstOrDefault();
        }

        return (accept, contentType);
    }

    private static async Task CaptureRequestBodyAsync(
        HttpRequestData httpRequest,
        FunctionContext context,
        string? contentTypeHeader)
    {
        if (!httpRequest.Body.CanRead)
        {
            return;
        }

        using var memoryStream = new MemoryStream();
        await httpRequest.Body.CopyToAsync(memoryStream);
        var bodyBytes = memoryStream.ToArray();

        if (bodyBytes.Length > 0 || contentTypeHeader == MediaTypeNames.Multipart.FormData)
        {
            context.Items[FunctionContextKeys.RequestBodyBytes] = bodyBytes;
            context.Items[FunctionContextKeys.RequestContentType] = contentTypeHeader ?? SerializationFactory.JsonContentType;
        }

        // Reset body stream position so downstream functions can still read it
        if (httpRequest.Body.CanSeek)
        {
            httpRequest.Body.Position = 0;
        }
    }

    [LoggerMessage(EventId = 5501, Level = LogLevel.Debug,
        Message = "Content negotiation: ContentType={ContentType}, preferred format={ResponseFormat}")]
    private partial void LogContentNegotiation(string? contentType, string responseFormat);
}
