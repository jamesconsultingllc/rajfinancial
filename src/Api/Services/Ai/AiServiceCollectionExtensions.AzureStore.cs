using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Azure Table Storage construction for the AI confirmation-token store.
/// </summary>
/// <remarks>
/// Split into its own partial file to keep the primary
/// <see cref="AiServiceCollectionExtensions"/> file under the S1200
/// type-fan-out cap. References to <see cref="TableServiceClient"/>,
/// <see cref="TableStorageConfirmationTokenStore"/>, the keyless
/// Table Storage helpers, and configuration types live here only.
/// </remarks>
internal static partial class AiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the system-assigned managed-identity credential used only when
    /// <c>Ai:Safety:Confirm:Storage:Authentication=SystemAssignedManagedIdentity</c>.
    /// <c>TryAdd</c> so both stores share one credential (whichever registration runs first wins,
    /// and both register the same factory) and a test double can be registered before either.
    /// </summary>
    private static void AddConfirmTokenTableStorageCredential(IServiceCollection services) =>
        services.TryAddSingleton(TableStorageCredential.CreateSystemAssigned);

    /// <summary>
    /// Runs before binding (AB#674): a section-shaped confirm-storage endpoint would otherwise make
    /// the binder throw a type error that does not name the setting (child keys only) or silently
    /// drop the children (value and child keys). Fails startup with a key-only message instead.
    /// </summary>
    private static void RejectSectionShapedConfirmStorageEndpoint(IConfiguration configuration) =>
        TableStorageAuthenticationSelector.RejectSectionShapedEndpoint<AiOptions>(
            configuration, AiOptionsValidator.ConfirmStorageTableServiceUriKey);

    /// <summary>
    /// An explicit null or object-shaped confirm-storage selector bypasses the type converter and
    /// would keep the <c>ConnectionString</c> default; mark it undefined so startup validation
    /// rejects it (AB#674). An absent selector is left untouched.
    /// </summary>
    private static void RejectMalformedConfirmStorageSelector(IConfiguration configuration, AiOptions options)
    {
        if (TableStorageAuthenticationSelector.IsPresentButNotAValue(
                configuration, AiOptionsValidator.ConfirmStorageAuthenticationKey)
            && options.Safety?.Confirm?.Storage is { } storage)
            storage.Authentication = TableStorageAuthenticationConverter.Unrecognized;
    }

    private static TableStorageConfirmationTokenStore CreateAzureStore(
        IServiceProvider sp,
        AiConfirmStorageOptions storageOptions) =>
        // One read of the options chooses the client, whether the store may create its table and, on the keyless
        // path, the table name read with the client, so none of them can disagree. The connection-string path reads
        // the current table name at first use, as before.
        storageOptions.Authentication switch
        {
            TableStorageAuthentication.ConnectionString => TableStoreActivator.Create<TableStorageConfirmationTokenStore>(
                sp, CreateConnectionStringClient(sp, storageOptions), TableProvisioning.CreateIfMissing, tableName: null),
            TableStorageAuthentication.SystemAssignedManagedIdentity => TableStoreActivator.Create<TableStorageConfirmationTokenStore>(
                sp,
                TableStorageClientFactory.CreateKeyless(sp, storageOptions.TableServiceUri, AiOptionsValidator.ConfirmStorageTableServiceUriKey),
                TableProvisioning.RequireExisting,
                storageOptions.TableName),
            _ => throw new InvalidOperationException(
                $"Unhandled {AiOptionsValidator.ConfirmStorageAuthenticationKey} value. {TableStorageAuthenticationRules.ValueNotShown} " +
                "AiOptionsValidator should have rejected this at startup."),
        };

    private static TableServiceClient CreateConnectionStringClient(
        IServiceProvider sp,
        AiConfirmStorageOptions storageOptions)
    {
        var configuration = sp.GetRequiredService<IConfiguration>();

        var connectionName = storageOptions.ConnectionStringName;
        if (string.IsNullOrWhiteSpace(connectionName))
        {
            throw new InvalidOperationException(
                "AI confirmation-token storage 'ConnectionStringName' is not configured. " +
                "Set 'Ai:Safety:Confirm:Storage:ConnectionStringName' (AiOptionsValidator should have rejected this at startup).");
        }

        var connectionString =
            configuration.GetConnectionString(connectionName)
            ?? configuration[connectionName]
            ?? Environment.GetEnvironmentVariable(connectionName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"AI confirmation-token storage connection '{connectionName}' is not configured. " +
                "Set it via ConnectionStrings, top-level config, or environment variable.");
        }

        return new TableServiceClient(connectionString);
    }
}
