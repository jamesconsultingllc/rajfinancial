using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Azure Table Storage construction for the AI confirmation-token store.
/// </summary>
/// <remarks>
/// Split into its own partial file to keep the primary
/// <see cref="AiServiceCollectionExtensions"/> file under the S1200
/// type-fan-out cap. References to <see cref="TableServiceClient"/>,
/// <see cref="TableStorageConfirmationTokenStore"/>, and configuration
/// types live here only.
/// </remarks>
internal static partial class AiServiceCollectionExtensions
{
    private static TableStorageConfirmationTokenStore CreateAzureStore(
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

        var tableServiceClient = new TableServiceClient(connectionString);
        return ActivatorUtilities.CreateInstance<TableStorageConfirmationTokenStore>(sp, tableServiceClient);
    }
}
