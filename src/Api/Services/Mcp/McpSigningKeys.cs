using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     The issuer's discovery document and signing keys. Until one has loaded, one request at a time
///     asks for it, and after a failure none does for a few seconds. From then on the configuration
///     manager's own caching applies.
/// </summary>
internal sealed class McpSigningKeys(
    IConfigurationManager<OpenIdConnectConfiguration> documents, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim firstLoad = new(1, 1);
    private volatile bool loaded;
    private long? failedAt;

    /// <exception cref="InvalidOperationException">No document has loaded and one failed just now.</exception>
    public async Task<OpenIdConnectConfiguration> GetAsync(CancellationToken cancellationToken)
    {
        if (loaded)
        {
            return await documents.GetConfigurationAsync(cancellationToken);
        }

        await firstLoad.WaitAsync(cancellationToken);
        try
        {
            if (failedAt is { } at && time.GetElapsedTime(at) < PauseAfterFailure)
            {
                throw new InvalidOperationException("The discovery document failed to load a moment ago.");
            }

            return await LoadFirstAsync(cancellationToken);
        }
        finally
        {
            firstLoad.Release();
        }
    }

    public void RequestRefresh() => documents.RequestRefresh();

    public void Dispose() => firstLoad.Dispose();

    private async Task<OpenIdConnectConfiguration> LoadFirstAsync(CancellationToken cancellationToken)
    {
        try
        {
            var document = await documents.GetConfigurationAsync(cancellationToken);
            loaded = true;
            return document;
        }
        // A request that gave up says nothing about the document.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            failedAt = time.GetTimestamp();
            throw;
        }
    }
}
