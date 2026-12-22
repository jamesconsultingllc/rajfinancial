using Azure.Data.Tables;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Builds the keyless (managed-identity) <see cref="TableServiceClient"/> shared by the
/// rate-limit and confirm-token stores, and maps an authentication mode to its table
/// provisioning policy.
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

    /// <summary>
    /// Only the connection-string path may create tables on first use. The keyless path, and any
    /// undefined value, requires infrastructure-provisioned tables (fail closed).
    /// </summary>
    /// <param name="authentication">The store's configured authentication mode.</param>
    /// <returns>
    /// <see cref="TableProvisioning.CreateIfMissing"/> for the connection-string mode; otherwise
    /// <see cref="TableProvisioning.RequireExisting"/>.
    /// </returns>
    public static TableProvisioning ProvisioningFor(TableStorageAuthentication authentication) =>
        authentication == TableStorageAuthentication.ConnectionString
            ? TableProvisioning.CreateIfMissing
            : TableProvisioning.RequireExisting;
}
