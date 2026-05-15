using System.Net.Http.Headers;
using MemoryPack;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Configuration;
using RajFinancial.Client.Core.Services.Auth;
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

    private async Task<T> SendMemoryPackAsync<T>(HttpMethod method, string relativeUri, CancellationToken cancellationToken)
    {
        if (!authService.Current.IsAuthenticated)
        {
            throw new ApiClientException("API call attempted while no user is signed in.");
        }

        string token;
        try
        {
            token = await authService.GetAccessTokenAsync(EntraConstants.ApiScope, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTokenAcquisitionFailed(ex, EntraConstants.ApiScope);
            throw new ApiClientException("Failed to acquire access token for API call.", inner: ex);
        }

        using var request = new HttpRequestMessage(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(ApiMediaTypes.BearerScheme, token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(ApiMediaTypes.MemoryPack));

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
            if (!response.IsSuccessStatusCode)
            {
                string bodyExcerpt = await ReadBodyExcerptAsync(response.Content, cancellationToken).ConfigureAwait(false);
                LogNonSuccessStatus((int)response.StatusCode, relativeUri);
                throw new ApiClientException(
                    $"API call to {relativeUri} failed with status {(int)response.StatusCode}.",
                    statusCode: response.StatusCode,
                    bodyExcerpt: bodyExcerpt);
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var result = MemoryPackSerializer.Deserialize<T>(bytes);
                if (result is null)
                {
                    throw new ApiClientException(
                        $"API call to {relativeUri} returned a MemoryPack null payload.",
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
        }
        finally
        {
            response.Dispose();
        }
    }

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
