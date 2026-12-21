using System.Buffers;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker.Http;
using RajFinancial.Api.Middleware.Content;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Builds the HTTP response for an <see cref="ApiErrorResponse"/>.
/// </summary>
/// <remarks>
/// Error bodies are always JSON, whatever format the request negotiated for success responses.
/// <see cref="ApiErrorResponse"/> has no MemoryPack formatter (its <c>Details</c> dictionary holds
/// arbitrary objects), so serializing it as MemoryPack would throw out of the exception handler,
/// and clients read error bodies as JSON. The writer deliberately takes no content type.
/// </remarks>
internal static class ApiErrorResponseWriter
{
    /// <summary>The content type of every error body.</summary>
    internal const string ContentType = SerializationFactory.JsonContentType;

    // Property names of the fallback body; they match ApiErrorResponse as the JSON serializer writes it.
    private const string CODE_PROPERTY = "code";
    private const string MESSAGE_PROPERTY = "message";
    private const string TRACE_ID_PROPERTY = "traceId";

    /// <summary>
    /// Creates a response with <paramref name="statusCode"/>, a JSON <paramref name="error"/> body
    /// and any <paramref name="additionalHeaders"/> (for example <c>Retry-After</c>).
    /// </summary>
    /// <param name="request">The request the response answers.</param>
    /// <param name="statusCode">The response status.</param>
    /// <param name="error">The body.</param>
    /// <param name="serializationFactory">Serializes the body as JSON.</param>
    /// <param name="additionalHeaders">Extra headers. One whose name is not an HTTP token or is
    /// reserved (see <see cref="HttpHeaderValidator.IsReservedName"/>), whose value is not visible
    /// ASCII, or that the response refuses, is dropped rather than written.</param>
    /// <param name="onHeaderRejected">Called with the loggable name (see
    /// <see cref="HttpHeaderValidator.ToLoggableName"/>) of each dropped header.</param>
    /// <param name="cancellationToken">Cancels serialization and the body write.</param>
    internal static async Task<HttpResponseData> CreateResponseAsync(
        HttpRequestData request,
        HttpStatusCode statusCode,
        ApiErrorResponse error,
        ISerializationFactory serializationFactory,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        Action<string>? onHeaderRejected = null,
        CancellationToken cancellationToken = default)
    {
        var response = request.CreateResponse(statusCode);
        SetJsonContentType(response);

        var bytes = await serializationFactory.SerializeAsync(error, ContentType, cancellationToken);

        if (additionalHeaders is not null)
        {
            // TrySetHeader writes each header, in order, as the filter reaches it.
            foreach (var rejected in additionalHeaders.Where(h => !TrySetHeader(response, h.Key, h.Value)))
            {
                onHeaderRejected?.Invoke(HttpHeaderValidator.ToLoggableName(rejected.Key));
            }
        }

        await response.Body.WriteAsync(bytes, cancellationToken);
        return response;
    }

    /// <summary>
    /// Sets one extra header, replacing any value already there.
    /// </summary>
    /// <returns>
    /// <c>false</c> when the header was not written: its name is not a token or is reserved, its
    /// value is not visible ASCII, or the header collection refused it (for example a typed header
    /// such as <c>Retry-After</c> whose value does not parse). One bad header never costs the
    /// error response its status or its other headers.
    /// </returns>
    private static bool TrySetHeader(HttpResponseData response, string name, string value)
    {
        if (!HttpHeaderValidator.IsValidName(name)
            || HttpHeaderValidator.IsReservedName(name)
            || !HttpHeaderValidator.IsValidValue(value))
        {
            return false;
        }

        try
        {
            if (response.Headers.Contains(name))
            {
                response.Headers.Remove(name);
            }

            response.Headers.Add(name, value);
            return true;
        }
        catch (System.Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            // The collection validates before it stores, so nothing of this header was written.
            return false;
        }
    }

    /// <summary>
    /// Creates the last-resort 500 response, for when <see cref="CreateResponseAsync"/> failed:
    /// a fixed JSON body with the <see cref="MiddlewareErrorCodes.InternalError"/> code, the generic
    /// <see cref="ClientErrorMessages.InternalError"/> message and <paramref name="traceId"/>. It
    /// depends on no serializer configuration and carries nothing from the failed attempt.
    /// </summary>
    /// <param name="request">The request the response answers.</param>
    /// <param name="traceId">The trace id for support; omitted from the body when null.</param>
    /// <param name="cancellationToken">Cancels the body write.</param>
    internal static async Task<HttpResponseData> CreateFallbackResponseAsync(
        HttpRequestData request,
        string? traceId,
        CancellationToken cancellationToken = default)
    {
        var response = request.CreateResponse(HttpStatusCode.InternalServerError);
        SetJsonContentType(response);
        await response.Body.WriteAsync(BuildFallbackBody(traceId), cancellationToken);
        return response;
    }

    private static void SetJsonContentType(HttpResponseData response)
    {
        // Remove the existing Content-Type header to prevent FormatException
        if (response.Headers.Contains(HttpHeaderNames.ContentType))
        {
            response.Headers.Remove(HttpHeaderNames.ContentType);
        }

        response.Headers.Add(HttpHeaderNames.ContentType, ContentType);
    }

    private static byte[] BuildFallbackBody(string? traceId)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(CODE_PROPERTY, MiddlewareErrorCodes.InternalError);
            writer.WriteString(MESSAGE_PROPERTY, ClientErrorMessages.InternalError);
            if (traceId is not null)
            {
                // WriteString JSON-encodes the value, so a malformed trace id cannot break the body.
                writer.WriteString(TRACE_ID_PROPERTY, traceId);
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
