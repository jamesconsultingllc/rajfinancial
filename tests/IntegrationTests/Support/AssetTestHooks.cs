using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Reqnroll;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>
/// Reqnroll hooks that keep asset-related tests isolated across runs by
/// wiping residual <c>Assets</c> rows for known test users before each
/// scenario tagged <c>@assets</c>.
/// </summary>
[Binding]
public sealed class AssetTestHooks(FunctionsHostFixture fixture)
{
    [BeforeScenario(Order = 10)]
    [Scope(Tag = "assets")]
    public async Task CleanupBeforeAssetScenarioAsync()
    {
        var connectionString = fixture.Configuration.GetConnectionString("SqlConnectionString")
                               ?? throw new InvalidOperationException(
                                   "SqlConnectionString is not configured. Set it in appsettings.local.json under " +
                                   "ConnectionStrings:SqlConnectionString. AssetTestHooks issues destructive DELETE " +
                                   "statements and must never silently skip cleanup.");

        var emails = EntityTestDataCleanup.ResolveTestEmails(fixture.Configuration);

        EntityTestDataCleanup.EnsureConnectionStringIsNonProduction(connectionString);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        var paramNames = emails.Select((_, i) => $"@e{i}").ToArray();
        var inClause = string.Join(", ", paramNames);

        // Match by UserProfile.Email (same approach as EntityTestDataCleanup) so this works
        // against both local unsigned-JWT mode and remote ROPC mode. The prior version derived
        // a deterministic UserId from the local email, which never matched the real Entra oid
        // stored in dev SQL and silently no-op'd against deployed environments.
        await using var cmd = new SqlCommand(
            $"DELETE FROM [Assets] WHERE [UserId] IN (SELECT [Id] FROM [UserProfiles] WHERE [Email] IN ({inClause}))",
            connection);

        for (var i = 0; i < emails.Count; i++)
        {
            cmd.Parameters.Add(new SqlParameter(paramNames[i], emails[i]));
        }

        await cmd.ExecuteNonQueryAsync();
    }
}
