using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MemoryPack;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Configuration;
using RajFinancial.Client.Core.Services.Auth;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Client.Core.Services.Api;

/// <summary>
/// MemoryPack-over-HTTP implementation of <see cref="IApiClient"/>.
/// </summary>
/// <remarks>
/// <para>
/// Acquires an access token via <see cref="IEntraAuthService.GetAccessTokenAsync"/>,
/// sets <c>Authorization: Bearer …</c> and <c>Accept: application/x-memorypack</c>, sends
/// the request, and deserializes the response body with
/// <see cref="MemoryPackSerializer.Deserialize{T}(System.ReadOnlySpan{byte}, MemoryPackSerializerOptions?)"/>.
/// </para>
/// <para>
/// HttpClient is supplied via constructor (no <c>HttpClientFactory</c> dependency in
/// <c>Client.Core</c> so the project stays framework-agnostic). The Avalonia host wires
/// a typed <c>HttpClient</c> with the configured <see cref="ApiClientOptions.BaseUrl"/>.
/// </para>
/// </remarks>
public sealed partial class MemoryPackApiClient : IApiClient
{
    private readonly HttpClient httpClient;
    private readonly IEntraAuthService authService;
    private readonly ILogger<MemoryPackApiClient> logger;

    /// <summary>Creates a new <see cref="MemoryPackApiClient"/>.</summary>
    public MemoryPackApiClient(
        HttpClient httpClient,
        IEntraAuthService authService,
        ILogger<MemoryPackApiClient> logger)
    {
        this.httpClient = httpClient;
        this.authService = authService;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<UserProfileResponse> GetMeAsync(CancellationToken cancellationToken = default)
        => await SendMemoryPackAsync<UserProfileResponse>(HttpMethod.Get, "api/auth/me", cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<AiAnsweredQuestion> AskAsync(AiAskRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await SendJsonAsync<AiAskRequest, AiAnsweredQuestion>(
                HttpMethod.Post, "api/ai/ask", request, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<TResponse> SendJsonAsync<TRequest, TResponse>(
        HttpMethod method,
        string relativeUri,
        TRequest body,
        CancellationToken cancellationToken)
    {
        if (!authService.Current.IsAuthenticated)
        {
            throw new ApiClientException("API call attempted while no user is signed in.", HttpStatusCode.Unauthorized);
        }

        string token = await AcquireTokenAsync(cancellationToken).ConfigureAwait(false);

        using var request = BuildJsonRequest(method, relativeUri, token, body);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            LogHttpRequestFailed(ex, relativeUri);
            throw new ApiClientException($"HTTP request to {relativeUri} failed.", inner: ex);
        }

        try
        {
            await ThrowIfNonSuccessAsync(response, relativeUri, cancellationToken).ConfigureAwait(false);
            return await ReadAndDeserializeAsync<TResponse>(response, relativeUri, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            response.Dispose();
        }
    }

    private static HttpRequestMessage BuildJsonRequest<TRequest>(
        HttpMethod method, string relativeUri, string token, TRequest body)
    {
        var request = new HttpRequestMessage(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(ApiMediaTypes.BearerScheme, token);
        // AI endpoints are JSON-only on both directions (per AiAnsweredQuestion remarks),
        // so we send JSON in and accept JSON out. No MemoryPack on this path.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(ApiMediaTypes.Json, 1.0));
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(body, JsonOptions);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(ApiMediaTypes.Json) { CharSet = "utf-8" };
        request.Content = content;
        return request;
    }

    private async Task<T> SendMemoryPackAsync<T>(HttpMethod method, string relativeUri, CancellationToken cancellationToken)
    {
        if (!authService.Current.IsAuthenticated)
        {
            throw new ApiClientException("API call attempted while no user is signed in.", HttpStatusCode.Unauthorized);
        }

        string token = await AcquireTokenAsync(cancellationToken).ConfigureAwait(false);

        using var request = BuildRequest(method, relativeUri, token);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            LogHttpRequestFailed(ex, relativeUri);
            throw new ApiClientException($"HTTP request to {relativeUri} failed.", inner: ex);
        }

        try
        {
            await ThrowIfNonSuccessAsync(response, relativeUri, cancellationToken).ConfigureAwait(false);
            return await ReadAndDeserializeAsync<T>(response, relativeUri, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            response.Dispose();
        }
    }

    private async Task<string> AcquireTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await authService.GetAccessTokenAsync(EntraConstants.ApiScope, allowInteraction: false, cancellationToken).ConfigureAwait(false);
        }
        catch (InteractionRequiredException ex)
        {
            LogTokenAcquisitionFailed(ex, EntraConstants.ApiScope);
            // Surface as 401-equivalent so VM logic can display a re-auth message
            // without leaking the MSAL-specific exception type into the UI layer.
            throw new ApiClientException(
                "Silent token acquisition failed; user must sign in again.",
                statusCode: System.Net.HttpStatusCode.Unauthorized,
                inner: ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTokenAcquisitionFailed(ex, EntraConstants.ApiScope);
            throw new ApiClientException("Failed to acquire access token for API call.", inner: ex);
        }
    }

    private static HttpRequestMessage BuildRequest(HttpMethod method, string relativeUri, string token)
    {
        var request = new HttpRequestMessage(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(ApiMediaTypes.BearerScheme, token);
        // Both Accept media types in preference order. The server's content
        // negotiator may force JSON in Development (SerializationFactory.cs
        // returns JsonContentType when AZURE_FUNCTIONS_ENVIRONMENT == "Development")
        // — we honor the actual Content-Type on the response below rather than
        // assuming MemoryPack.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(ApiMediaTypes.MemoryPack, 1.0));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(ApiMediaTypes.Json, 0.8));
        return request;
    }

    private async Task ThrowIfNonSuccessAsync(HttpResponseMessage response, string relativeUri, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        string bodyExcerpt = await ReadBodyExcerptAsync(response.Content, cancellationToken).ConfigureAwait(false);
        LogNonSuccessStatus((int)response.StatusCode, relativeUri);
        throw new ApiClientException(
            $"API call to {relativeUri} failed with status {(int)response.StatusCode}.",
            statusCode: response.StatusCode,
            bodyExcerpt: bodyExcerpt);
    }

    private async Task<T> ReadAndDeserializeAsync<T>(HttpResponseMessage response, string relativeUri, CancellationToken cancellationToken)
    {
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        string? contentType = response.Content.Headers.ContentType?.MediaType;
        try
        {
            T? result = DeserializeByContentType<T>(bytes, contentType);
            if (result is null)
            {
                throw new ApiClientException(
                    $"API call to {relativeUri} returned a null payload.",
                    statusCode: response.StatusCode);
            }
            LogRequestOk(relativeUri, bytes.Length);
            return result;
        }
        catch (MemoryPackSerializationException ex)
        {
            LogDeserializationFailed(ex, relativeUri);
            throw new ApiClientException(
                $"Failed to deserialize MemoryPack response from {relativeUri}.",
                statusCode: response.StatusCode,
                inner: ex);
        }
        catch (JsonException ex)
        {
            LogDeserializationFailed(ex, relativeUri);
            throw new ApiClientException(
                $"Failed to deserialize JSON response from {relativeUri}.",
                statusCode: response.StatusCode,
                inner: ex);
        }
    }

    private static T? DeserializeByContentType<T>(byte[] bytes, string? contentType)
    {
        // Honor the server's actual Content-Type rather than the Accept we sent.
        // The Functions host (SerializationFactory) forces JSON in Development
        // regardless of Accept, so we must support both wire formats to make
        // GetMeAsync work in both local-dev and production.
        if (string.Equals(contentType, ApiMediaTypes.Json, StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Deserialize<T>(bytes, JsonOptions);
        }
        // Default to MemoryPack when the server returns application/x-memorypack
        // or when no Content-Type was advertised (treat as the negotiated default).
        return MemoryPackSerializer.Deserialize<T>(bytes);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<string> ReadBodyExcerptAsync(HttpContent content, CancellationToken cancellationToken)
    {
        const int MAX_EXCERPT = 512;
        try
        {
            string body = await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return body.Length <= MAX_EXCERPT ? body : body[..MAX_EXCERPT];
        }
        catch
        {
            return string.Empty;
        }
    }
}
