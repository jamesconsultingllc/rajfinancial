using Microsoft.Extensions.Hosting;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Startup validation shared by every store that supports <see cref="TableStorageAuthentication"/>
/// (rate-limit counters, AI confirm tokens). Messages name configuration keys only and never
/// echo configured values.
/// </summary>
internal static class TableStorageAuthenticationRules
{
    /// <summary>
    /// Appends a failure when the mode is undefined; when the keyless mode is used in Development
    /// or without a valid endpoint; or when an endpoint is set on the connection-string path
    /// (a half-applied switch).
    /// </summary>
    /// <param name="authentication">Configured mode.</param>
    /// <param name="tableServiceUri">Configured endpoint (never echoed).</param>
    /// <param name="authenticationKey">Configuration key of the mode, for messages.</param>
    /// <param name="tableServiceUriKey">Configuration key of the endpoint, for messages.</param>
    /// <param name="environment">Host environment; the keyless mode is rejected in Development.</param>
    /// <param name="failures">Failure list to append to.</param>
    public static void Validate(
        TableStorageAuthentication authentication,
        string? tableServiceUri,
        string authenticationKey,
        string tableServiceUriKey,
        IHostEnvironment environment,
        List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(failures);

        switch (authentication)
        {
            case TableStorageAuthentication.ConnectionString:
                // Only null or empty is unset; a white-space-only value is an incomplete setting.
                if (!string.IsNullOrEmpty(tableServiceUri))
                {
                    failures.Add(
                        $"{tableServiceUriKey} must not be set unless {authenticationKey}=" +
                        $"{nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} (prevents a half-applied switch). " +
                        "The configured value is not shown.");
                }
                break;

            case TableStorageAuthentication.SystemAssignedManagedIdentity:
                // Local hosts have no system-assigned identity, and this path accepts only
                // public-cloud endpoints, so Azurite is unsupported; rejecting here also stops a
                // developer process on an Azure VM from reaching a cloud table with that VM's
                // identity. Hosted Function Apps run as Production unless
                // AZURE_FUNCTIONS_ENVIRONMENT says otherwise.
                if (environment.IsDevelopment())
                {
                    failures.Add(
                        $"{authenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} " +
                        $"is not supported in Development; use {nameof(TableStorageAuthentication.ConnectionString)} (Azurite) locally.");
                }

                if (!TableStorageEndpointRules.TryNormalize(tableServiceUri, out _))
                    failures.Add($"{tableServiceUriKey} {TableStorageEndpointRules.InvalidEndpointMessage}");
                break;

            default:
                failures.Add(
                    $"{authenticationKey} is not a defined value (the configured value is not shown). Use " +
                    $"{nameof(TableStorageAuthentication.ConnectionString)} or " +
                    $"{nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)}.");
                break;
        }
    }
}
