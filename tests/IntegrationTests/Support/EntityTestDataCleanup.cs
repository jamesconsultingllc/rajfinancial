using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    private const string LOCAL_DB = "(localdb)";
    private const string ALLOWED_SQL_HOSTS = "INTEGRATION_TEST_ALLOWED_SQL_HOSTS";
    /// <summary>The only catalog local cleanup accepts, as documented in the IntegrationTests README.</summary>
    internal const string LocalCatalog = "RajFinancial_Dev";
    internal const string ConnectionName = "SqlConnectionString";
    internal const string ScratchHostKey = "ENTITY_CLEANUP_SQL_HOSTNAME";
    internal const int OwnershipConflict = 51000;
    internal const string ProductionSqlHost = "rajfinancial.database.windows.net";
    /// <summary>The refusal ValidateTarget raises for a target that passes the host allowlist but is still invalid.</summary>
    internal const string InvalidTargetMessage = "Refusing entity cleanup: invalid SQL target for the selected Functions host.";

    /// <summary>
    /// The tenant of every locally provisioned fixture profile: unsigned fixture tokens carry no <c>tid</c> claim.
    /// </summary>
    internal static readonly Guid LocalTenant = Guid.Empty;
    private static readonly HashSet<string> LocalHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        LocalTestHost.Name, LocalTestHost.Address, "(local)", "."
    };

    /// <summary>
    /// Emails of known test users used in <c>Entities.feature</c> and <c>EntityRoles.feature</c>
    /// when running in <b>local mode</b> (unsigned JWTs against <c>localhost:7071</c>).
    /// </summary>
    public static readonly IReadOnlyList<string> KnownTestEmails =
    [
        "owner@rajfinancial.com",
        "other@rajfinancial.com",
        "admin@rajfinancial.com",
        "attacker@rajfinancial.com",
        "victim@rajfinancial.com"
    ];

    private static readonly string LocalOwners = SerializeIdentities(KnownTestEmails);
    private static readonly string LocalRoleUsers = SerializeIdentities(KnownTestEmails.Append(TestAuthHelper.LocalAdminEmail));

    // Reset and seed provision the contact administrator, but its entities do not belong to this fixture.
    private static string SerializeIdentities(IEnumerable<string> emails) => JsonSerializer.Serialize(emails.Select(email =>
        new { Id = TestClaimsBuilder.DeterministicUserId(email), Email = email, CanDelete = KnownTestEmails.Contains(email) }));

    /// <summary>Clean the selected fixture's entities and their cascading roles, never profiles.</summary>
    /// <param name="fixture">
    /// The Functions host fixture whose configuration selects the SQL target. A local fixture deletes only the
    /// verified deterministic test identities in one serializable transaction; a deployed one keeps email-based cleanup.
    /// </param>
    /// <param name="seedsContacts">
    /// <see langword="true"/> for role scenarios, which locally also check the contact administrator's identity for
    /// conflicts without ever deleting its entities. A deployed fixture ignores it.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The connection string is missing, the SQL target is invalid for the selected host, the disposable-instance check
    /// is requested for a deployed host, or the connected instance is not the expected disposable container.
    /// </exception>
    /// <exception cref="SqlException">
    /// Error <see cref="OwnershipConflict"/> when a profile conflicts with a synthetic identity; nothing is deleted.
    /// </exception>
    public static async Task CleanupAsync(FunctionsHostFixture fixture, bool seedsContacts)
    {
        var configuration = fixture.Configuration;
        var connectionString = configuration.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SqlConnectionString is not configured. Set it in appsettings.local.json under " +
                "ConnectionStrings:SqlConnectionString, or via the ConnectionStrings__SqlConnectionString " +
                "environment variable. This helper issues destructive DELETE " +
                "statements and must never silently skip cleanup — a misconfigured CI run would " +
                "then corrupt scenarios with stale rows from previous runs.");
        }

        ValidateTarget(connectionString, fixture.IsLocal);
        var scratchHost = configuration[ScratchHostKey];
        if (scratchHost is not null && !fixture.IsLocal)
            throw new InvalidOperationException("The disposable SQL regression requires local Functions.");

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        if (fixture.IsLocal)
        {
            await CleanupLocalAsync(connection, seedsContacts ? LocalRoleUsers : LocalOwners, scratchHost);
            return;
        }

        // Deployed dev uses real Entra object IDs, not local deterministic IDs.
        var emails = ResolveTestEmails(configuration);

        // Build a parameterised IN clause. SqlClient has no first-class array-param support
        // so we construct one placeholder per email.
        var paramNames = emails.Select((_, i) => $"@e{i}").ToArray();
        var inClause = string.Join(", ", paramNames);

        // EntityRoles cascade-delete with their parent Entity (configured in
        // EntityRoleConfiguration with DeleteBehavior.Cascade), so we only need to delete
        // the Entities themselves — SQL Server handles the EntityRoles rows automatically.
        var commands = new[]
        {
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

    internal static void ValidateTarget(string connectionString, bool isLocal, string? allowedHosts = null)
    {
        EnsureConnectionStringIsNonProduction(connectionString, allowedHosts);
        var sql = new SqlConnectionStringBuilder(connectionString);
        var target = Regex.Match(sql.DataSource.Trim(),
            @"\A(?:tcp:)?(?<host>[a-z0-9.-]+)(?:,(?<port>[0-9]{1,5})|\\[\w-]+)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var host = target.Groups["host"].Value.ToLowerInvariant();
        var portGroup = target.Groups["port"];
        var local = host is LocalTestHost.Name or LocalTestHost.Address;
        if (!target.Success || local != isLocal ||
            (!local && LocalTestHost.IsLocalAlias(host)) || host.TrimEnd('.') == ProductionSqlHost ||
            (portGroup.Success && (!ushort.TryParse(portGroup.Value, out var port) || port == 0)) ||
            (isLocal && !sql.InitialCatalog.Equals(LocalCatalog, StringComparison.OrdinalIgnoreCase)) ||
            sql.FailoverPartner.Length != 0 || sql.AttachDBFilename.Length != 0)
        {
            throw new InvalidOperationException(InvalidTargetMessage);
        }
    }

    internal static async Task VerifyScratchHostAsync(SqlConnection connection, string expectedHost, SqlTransaction? transaction = null)
    {
        await using var command = new SqlCommand("SELECT SERVERPROPERTY('MachineName');", connection, transaction);
        if (await command.ExecuteScalarAsync() is not string actual ||
            !actual.Equals(expectedHost, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The connected SQL instance is not the disposable container for this run.");
    }

    private static async Task CleanupLocalAsync(SqlConnection connection, string identities, string? scratchHost)
    {
        // Serializable holds both matched profiles and missing email ranges until the cascade commits.
        // SQL equality finds collation-equivalent competitors; byte equality requires the exact fixture email,
        // and any tenant other than the fixture's is a profile the fixture did not provision.
        const string sql = """
            DECLARE @owners TABLE (Id uniqueidentifier PRIMARY KEY, Email nvarchar(max) NOT NULL, CanDelete bit NOT NULL);
            INSERT @owners SELECT Id, Email, CanDelete FROM OPENJSON(@pairs)
            WITH (Id uniqueidentifier, Email nvarchar(max), CanDelete bit);

            IF EXISTS (
                SELECT 1 FROM dbo.UserProfiles p
                JOIN @owners o ON p.Id = o.Id OR p.Email COLLATE Latin1_General_100_CI_AS = o.Email
                WHERE p.Id <> o.Id OR p.TenantId <> @tenant OR p.Email IS NULL
                   OR CONVERT(varbinary(max), p.Email) <> CONVERT(varbinary(max), o.Email)
            )
                THROW @ownershipConflict, 'Refusing entity cleanup: ambiguous synthetic ownership. Check UserProfiles for conflicting test IDs, emails or tenants.', 1;

            DELETE e FROM dbo.Entities e
            JOIN dbo.UserProfiles p ON p.Id = e.UserId AND p.TenantId = @tenant
            JOIN @owners o ON o.Id = p.Id AND o.Email = p.Email AND o.CanDelete = 1;
            """;
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        if (scratchHost is not null)
            await VerifyScratchHostAsync(connection, scratchHost, transaction);

        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add("@pairs", SqlDbType.NVarChar, -1).Value = identities;
        command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = LocalTenant;
        command.Parameters.Add("@ownershipConflict", SqlDbType.Int).Value = OwnershipConflict;
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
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
    internal static void EnsureConnectionStringIsNonProduction(string connectionString, string? allowedHosts = null)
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
            ProductionSqlHost,
        };

        if (deniedHosts.Contains(host) || host.Contains("prod", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing to run destructive test cleanup against known/suspected production data source '{dataSource}'. " +
                "EntityTestDataCleanup issues unguarded DELETE statements and must never run against production.");
        }

        var allowed = new HashSet<string>(LocalHosts, StringComparer.OrdinalIgnoreCase);

        // Allow opting in additional non-prod hosts (e.g., a CI dev SQL server) via env var.
        var extraHosts = allowedHosts ?? Environment.GetEnvironmentVariable(ALLOWED_SQL_HOSTS);
        if (!string.IsNullOrWhiteSpace(extraHosts))
        {
            foreach (var extra in extraHosts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                allowed.Add(extra);
            }
        }

        var isAllowed = allowed.Contains(host)
            || host.StartsWith(LOCAL_DB, StringComparison.OrdinalIgnoreCase);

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
