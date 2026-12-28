using Azure.Data.Tables;
using Microsoft.Extensions.DependencyInjection;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Builds the keyless (managed-identity) <see cref="TableServiceClient"/> shared by the
/// rate-limit and confirm-token stores.
/// </summary>
internal static class TableStorageClientFactory
{
    /// <summary>
    /// Creates a client for <paramref name="endpoint"/> authenticated only by the registered
    /// <see cref="TableStorageCredential"/>. Never reads a connection string, never falls back
    /// to a key or another credential, and performs no I/O.
    /// </summary>
    /// <param name="services">Provider holding the <see cref="TableStorageCredential"/>.</param>
    /// <param name="endpoint">Configured table service endpoint (validated again here).</param>
    /// <param name="settingKey">Configuration key named in the error; the value is never echoed.</param>
    /// <exception cref="InvalidOperationException">The endpoint is missing or invalid.</exception>
    public static TableServiceClient CreateKeyless(IServiceProvider services, string? endpoint, string settingKey)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (!TableStorageEndpointRules.TryNormalize(endpoint, out var normalized))
            throw new InvalidOperationException($"{settingKey} {TableStorageEndpointRules.InvalidEndpointMessage}");

        return new TableServiceClient(normalized, services.GetRequiredService<TableStorageCredential>());
    }
}
