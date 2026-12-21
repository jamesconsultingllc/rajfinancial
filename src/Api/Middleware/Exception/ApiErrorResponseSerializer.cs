using RajFinancial.Api.Middleware.Content;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Serializes <see cref="ApiErrorResponse"/> bodies for error responses.
/// </summary>
/// <remarks>
/// Error bodies are always JSON, whatever format the request negotiated for success responses.
/// <see cref="ApiErrorResponse"/> has no MemoryPack formatter (its <c>Details</c> dictionary holds
/// arbitrary objects), so serializing it as MemoryPack would throw out of the exception handler,
/// and clients read error bodies as JSON.
/// </remarks>
internal static class ApiErrorResponseSerializer
{
    /// <summary>The content type of every error body.</summary>
    internal const string ContentType = SerializationFactory.JsonContentType;

    /// <summary>Serializes <paramref name="error"/> as JSON.</summary>
    internal static Task<byte[]> SerializeAsync(
        ISerializationFactory serializationFactory,
        ApiErrorResponse error,
        CancellationToken cancellationToken = default) =>
        serializationFactory.SerializeAsync(error, ContentType, cancellationToken);
}
