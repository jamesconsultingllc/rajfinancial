using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>
/// Test-only helper that wipes entity/role data for well-known test users between scenarios.
/// </summary>
/// <remarks>
/// Integration tests cannot tolerate residual rows from prior runs (for example, a duplicate
/// slug assertion or a "cannot create a second Personal" assertion breaks when an earlier run
/// left rows behind). This helper uses direct SQL to wipe
/// <c>EntityRoles</c> and <c>Entities</c> for a fixed set of test users before each scenario.
/// It never touches production data — the connection string must point at a local SQL Server
/// instance or a host explicitly opted-in via the <c>INTEGRATION_TEST_ALLOWED_SQL_HOSTS</c>
/// environment variable, and any host containing <c>"prod"</c> is always rejected.
/// </remarks>
internal static class EntityTestDataCleanup
{
    /// <summary>
    /// Emails of known test users used in <c>Entities.feature</c> and <c>EntityRoles.feature</c>
    /// when running in <b>local mode</b> (unsigned JWTs against <c>localhost:7071</c>).
    /// </summary>
    /// <remarks>
    /// In remote mode (ROPC against deployed dev), the actual UPNs come from configuration
    /// (<c>Entra:TestUsers:{Client|Administrator|Advisor}</c>). <see cref="CleanupAsync"/>
    /// merges both lists so the same hook works in both modes — the configured emails are
    /// what UserProfile.Email rows actually carry in dev SQL, and the hardcoded ones are
    /// what local unsigned-JWT scenarios produce.
    /// </remarks>
    public static readonly IReadOnlyList<string> KnownTestEmails =
    [
        "owner@rajfinancial.com",
        "other@rajfinancial.com",
        "admin@rajfinancial.com",
        "attacker@rajfinancial.com",
        "victim@rajfinancial.com"
    ];

    /// <summary>
    /// Deletes all <c>EntityRoles</c> and <c>Entities</c> rows belonging to known test users.
    /// The cleanup matches by <c>UserProfile.Email</c> so it works in both local (unsigned JWT)
    /// and remote (ROPC against Entra) modes — the prior version matched by a deterministic
    /// UserId derived from the local-mode email, which never matched the real Entra oid stored
    /// in dev SQL and so silently no-op'd against deployed environments.
    /// <c>UserProfileProvisioningMiddleware</c> re-creates the Personal entity on the next authenticated request.
    /// </summary>
    /// <param name="configuration">Test configuration (reads <c>ConnectionStrings:SqlConnectionString</c>
    /// and <c>Entra:TestUsers:{Client|Administrator|Advisor}</c>).</param>
    public static async Task CleanupAsync(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("SqlConnectionString");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SqlConnectionString is not configured. Set it in appsettings.local.json under " +
                "ConnectionStrings:SqlConnectionString, or via the ConnectionStrings__SqlConnectionString " +
                "environment variable. This helper issues destructive DELETE " +
                "statements and must never silently skip cleanup — a misconfigured CI run would " +
                "then corrupt scenarios with stale rows from previous runs.");
        }

        EnsureConnectionStringIsNonProduction(connectionString);

        var emails = ResolveTestEmails(configuration);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        // Build a parameterised IN clause. SqlClient has no first-class array-param support
        // so we construct one placeholder per email.
        var paramNames = emails.Select((_, i) => $"@e{i}").ToArray();
        var inClause = string.Join(", ", paramNames);

        // Order matters: EntityRoles FK to Entities. Delete roles first.
        // UserProfile rows are intentionally retained — provisioning middleware reuses them by oid,
        // and FK from Assets.UserId would block a UserProfile delete here anyway.
        var commands = new[]
        {
            $"DELETE FROM [EntityRoles] WHERE [EntityId] IN (SELECT [Id] FROM [Entities] WHERE [UserId] IN (SELECT [Id] FROM [UserProfiles] WHERE [Email] IN ({inClause})))",
            $"DELETE FROM [Entities] WHERE [UserId] IN (SELECT [Id] FROM [UserProfiles] WHERE [Email] IN ({inClause}))"
        };

        foreach (var sql in commands)
        {
            await using var cmd = new SqlCommand(sql, connection);
            for (var i = 0; i < emails.Count; i++)
            {
                cmd.Parameters.Add(new SqlParameter(paramNames[i], emails[i]));
            }

            await cmd.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Resolves the full set of test user emails to clean up: the hardcoded local-mode list
    /// PLUS any configured remote-mode UPNs from <c>Entra:TestUsers:*</c>. Deduplicates
    /// case-insensitively so a remote run that happens to share an email with the local set
    /// only produces one parameter.
    /// </summary>
    internal static IReadOnlyList<string> ResolveTestEmails(IConfiguration configuration)
    {
        var emails = new HashSet<string>(KnownTestEmails, StringComparer.OrdinalIgnoreCase);

        foreach (var role in new[] { "Client", "Administrator", "Advisor" })
        {
            var configured = configuration[$"Entra:TestUsers:{role}"];
            if (!string.IsNullOrWhiteSpace(configured))
            {
                emails.Add(configured);
            }
        }

        return [.. emails];
    }

    /// <summary>
    /// Safety guard: refuse to run destructive DELETE statements against a production database.
    /// Parses the connection string and requires the DataSource to be either a local SQL Server
    /// instance or a host explicitly listed in the <c>INTEGRATION_TEST_ALLOWED_SQL_HOSTS</c>
    /// environment variable (semicolon-separated). Any host containing the substring
    /// <c>"prod"</c> is always rejected, regardless of allowlist contents.
    /// </summary>
    internal static void EnsureConnectionStringIsNonProduction(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource?.Trim() ?? string.Empty;

        // Strip named-instance and port qualifiers (e.g., "localhost,1433" or "localhost\\SQLEXPRESS"
        // or "tcp:rajfinancial-dev.database.windows.net,1433").
        var host = dataSource
            .Split(',')[0]
            .Split('\\')[0]
            .Trim();

        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            host = host[4..];
        }

        // Hard reject explicitly-known production hosts (substring check below catches obvious
        // names like "*-prod-*", but the canonical prod host has no "prod" token in its name).
        var deniedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rajfinancial.database.windows.net",
        };

        if (deniedHosts.Contains(host) || host.Contains("prod", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing to run destructive test cleanup against known/suspected production data source '{dataSource}'. " +
                "EntityTestDataCleanup issues unguarded DELETE statements and must never run against production.");
        }

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "localhost",
            "127.0.0.1",
            "(local)",
            ".",
        };

        // Allow opting in additional non-prod hosts (e.g., a CI dev SQL server) via env var.
        var extraHosts = Environment.GetEnvironmentVariable("INTEGRATION_TEST_ALLOWED_SQL_HOSTS");
        if (!string.IsNullOrWhiteSpace(extraHosts))
        {
            foreach (var extra in extraHosts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                allowed.Add(extra);
            }
        }

        var isAllowed = allowed.Contains(host)
            || host.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase);

        if (!isAllowed)
        {
            throw new InvalidOperationException(
                $"Refusing to run destructive test cleanup against unapproved data source '{dataSource}'. " +
                "EntityTestDataCleanup issues unguarded DELETE statements and is only safe against a " +
                "local or explicitly-allowlisted ephemeral database. " +
                "Allowed hosts: localhost, 127.0.0.1, (local), ., (localdb)\\*. " +
                "Add additional non-prod hosts via the INTEGRATION_TEST_ALLOWED_SQL_HOSTS environment " +
                "variable (semicolon-separated).");
        }
    }
}
