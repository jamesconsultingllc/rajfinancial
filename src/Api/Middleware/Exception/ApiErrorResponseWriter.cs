using System.Net;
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

    /// <summary>
    /// Creates a response with <paramref name="statusCode"/>, a JSON <paramref name="error"/> body
    /// and any <paramref name="additionalHeaders"/> (for example <c>Retry-After</c>).
    /// </summary>
    internal static async Task<HttpResponseData> CreateResponseAsync(
        HttpRequestData request,
        HttpStatusCode statusCode,
        ApiErrorResponse error,
        ISerializationFactory serializationFactory,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        CancellationToken cancellationToken = default)
    {
        var response = request.CreateResponse(statusCode);

        // Remove the existing Content-Type header to prevent FormatException
        if (response.Headers.Contains(HttpHeaderNames.ContentType))
        {
            response.Headers.Remove(HttpHeaderNames.ContentType);
        }

        var bytes = await serializationFactory.SerializeAsync(error, ContentType, cancellationToken);
        response.Headers.Add(HttpHeaderNames.ContentType, ContentType);

        if (additionalHeaders is not null)
        {
            foreach (var header in additionalHeaders)
            {
                if (response.Headers.Contains(header.Key))
                {
                    response.Headers.Remove(header.Key);
                }

                response.Headers.Add(header.Key, header.Value);
            }
        }

        await response.Body.WriteAsync(bytes, cancellationToken);
        return response;
    }
}
