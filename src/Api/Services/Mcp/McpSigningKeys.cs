using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     The issuer's discovery document and signing keys. Until one has loaded there is one load at a
///     time, which belongs to no request: each waits for it as long as its own time allows. After a
///     failed load none is started for a few seconds. From then on the configuration manager's own
///     caching applies.
/// </summary>
internal sealed class McpSigningKeys(
    IConfigurationManager<OpenIdConnectConfiguration> documents, TimeProvider time)
{
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromSeconds(5);

    private readonly Lock gate = new();
    private volatile bool loaded;
    private Task<OpenIdConnectConfiguration>? firstLoad;
    private long failedAt;

    /// <exception cref="InvalidOperationException">No document has loaded and the last try failed.</exception>
    public Task<OpenIdConnectConfiguration> GetAsync(CancellationToken cancellationToken) =>
        loaded
            ? documents.GetConfigurationAsync(cancellationToken)
            : FirstLoad().WaitAsync(cancellationToken);

    public void RequestRefresh() => documents.RequestRefresh();

    // The load under way, or the failed one while its pause lasts; otherwise a new one.
    private Task<OpenIdConnectConfiguration> FirstLoad()
    {
        lock (gate)
        {
            var failed = firstLoad is { IsFaulted: true } or { IsCanceled: true };
            if (firstLoad is null || (failed && time.GetElapsedTime(failedAt) >= PauseAfterFailure))
            {
                // Started off this thread, so that nothing of the fetch runs under the gate.
                firstLoad = Task.Run(LoadAsync);
            }

            return firstLoad;
        }
    }

    private async Task<OpenIdConnectConfiguration> LoadAsync()
    {
        try
        {
            var document = await documents.GetConfigurationAsync(CancellationToken.None);
            loaded = true;
            return document;
        }
        catch
        {
            // Set before the task ends, so whoever sees it failed also sees when.
            failedAt = time.GetTimestamp();
            throw;
        }
    }
}
