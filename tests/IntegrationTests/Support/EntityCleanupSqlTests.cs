using System.Data;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>Exercises the real cleanup transaction on an explicitly identified, empty scratch instance.</summary>
[Trait("Category", "localJwtOnly")]
public sealed class EntityCleanupSqlTests
{
    private const int LOCK_TIMEOUT = 1222;
    private const int EMAIL_LENGTH = 256;
    private const int DEFAULT_SQL_PORT = 1433;
    private const int DEFAULT_FUNCTIONS_PORT = 7071;
    private const string CONFLICT = "UPDATE dbo.UserProfiles SET Email = @email WHERE Id = @outsider AND TenantId = @tenant;";
    private const string BOUNDED_CONFLICT = "SET LOCK_TIMEOUT 1200; " + CONFLICT;
    private static readonly TimeSpan BlockDeadline = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly string OwnerEmail = EntityTestDataCleanup.KnownTestEmails[0];
    private static readonly Guid Owner = Guid.Parse(TestClaimsBuilder.DeterministicUserId(OwnerEmail));
    private static readonly string OtherEmail = EntityTestDataCleanup.KnownTestEmails[1];
    private static readonly Guid Other = Guid.Parse(TestClaimsBuilder.DeterministicUserId(OtherEmail));
    private static readonly Guid Admin = Guid.Parse(TestClaimsBuilder.DeterministicUserId(TestAuthHelper.LocalAdminEmail));
    private readonly Guid outsider = Guid.NewGuid();
    private readonly Guid tenant = Guid.NewGuid();

    [ScratchSqlTheory]
    [InlineData(EntityTestHooks.EntityTag)]
    [InlineData(EntityTestHooks.RoleTag)]
    public async Task OnlyVerifiedOwnersAndTheirRolesAreRemoved(string tag)
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var expectedHost = config[EntityTestDataCleanup.ScratchHostKey];
        if (expectedHost is null || !Regex.IsMatch(expectedHost, @"\Arf-[a-f0-9]{12}\z"))
            throw new InvalidOperationException("Expected a fresh, run-specific SQL container hostname.");

        var fixture = new FunctionsHostFixture(config);
        using var client = fixture.Client;
        var target = config.GetConnectionString(EntityTestDataCleanup.ConnectionName);
        if (!fixture.IsLocal || client.BaseAddress is not { IsDefaultPort: false } origin || origin.Scheme != Uri.UriSchemeHttps ||
            origin.Port == DEFAULT_FUNCTIONS_PORT || string.IsNullOrWhiteSpace(target))
            throw new InvalidOperationException("Explicit local HTTPS and scratch SQL ports are required.");
        EntityTestDataCleanup.ValidateTarget(target, isLocal: true);
        // Never transparently reconnect a verified writer to a replacement listener.
        var sql = new SqlConnectionStringBuilder(target) { ConnectRetryCount = 0 };
        var source = sql.DataSource.Split(',');
        if (source.Length != 2 || !int.TryParse(source[1], out var port) || port == DEFAULT_SQL_PORT)
            throw new InvalidOperationException("A separate scratch SQL port is required.");
        await fixture.EnsureHostIsRunningAsync();

        await using var db = new SqlConnection(sql.ConnectionString);
        await using var writer = new SqlConnection(sql.ConnectionString);
        foreach (var connection in new[] { db, writer })
        {
            await connection.OpenAsync();
            await EntityTestDataCleanup.VerifyScratchHostAsync(connection, expectedHost);
        }

        await SeedAsync(db);
        Func<Task> cleanup = () => EntityTestHooks.CleanupForTagsAsync(fixture.ForEntityScenario(), [tag]);
        try
        {
            var seeded = await SnapshotAsync(db);
            seeded.Select(row => row.User).Should().BeEquivalentTo([Owner, Other, Admin, outsider]);
            seeded.Should().OnlyContain(row => row.Entity != null && row.Role != null);

            // Challenge the deleting connection independently of the two verified seed connections.
            config[EntityTestDataCleanup.ScratchHostKey] = expectedHost[..^1] + (expectedHost[^1] == '0' ? '1' : '0');
            await cleanup.Should().ThrowAsync<InvalidOperationException>().WithMessage("*disposable container*");
            (await SnapshotAsync(db)).Should().BeEquivalentTo(seeded);
            config[EntityTestDataCleanup.ScratchHostKey] = expectedHost;

            await ExecuteAsync(db, CONFLICT);
            await AssertConflictAsync(db, cleanup);
            await ExecuteAsync(db, "UPDATE dbo.UserProfiles SET Email = @outsideEmail WHERE Id = @outsider AND TenantId = @tenant;");

            if (tag == EntityTestHooks.RoleTag)
            {
                await ExecuteAsync(db, "UPDATE dbo.UserProfiles SET Email = @outsideEmail WHERE Id = @admin AND TenantId = @tenant;");
                await AssertConflictAsync(db, cleanup);
                await ExecuteAsync(db, "UPDATE dbo.UserProfiles SET Email = @adminEmail WHERE Id = @admin AND TenantId = @tenant;");
            }

            var expected = seeded.Select(row => row.User == Owner || row.User == Other
                ? row with { Entity = null, Role = null } : row).ToArray();
            await AssertOwnershipLockedAsync(db, writer, cleanup);
            (await SnapshotAsync(db)).Should().BeEquivalentTo(expected);
            await cleanup();
            (await SnapshotAsync(db)).Should().BeEquivalentTo(expected);
        }
        finally
        {
            await ExecuteAsync(db, """
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE e FROM dbo.Entities e JOIN dbo.UserProfiles p ON p.Id = e.UserId
                WHERE p.TenantId = @tenant AND p.Id IN (@owner, @other, @admin, @outsider);
                DELETE dbo.UserProfiles WHERE TenantId = @tenant AND Id IN (@owner, @other, @admin, @outsider);
                COMMIT;
                """);
        }
    }

    private async Task SeedAsync(SqlConnection db)
    {
        await using var seed = Command(db, """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF EXISTS (SELECT 1 FROM dbo.UserProfiles WITH (TABLOCKX))
                OR EXISTS (SELECT 1 FROM dbo.Entities)
                OR EXISTS (SELECT 1 FROM dbo.EntityRoles)
                THROW 51001, 'Expected the new, empty SQL container for this run.', 1;
            INSERT dbo.UserProfiles (Id, Email, DisplayName, FirstName, LastName, Role, TenantId,
                                     IsProfileComplete, IsActive, CreatedAt)
            SELECT Id, Email, 'Fixture', 'Fixture', 'Fixture', 'Client', @tenant, 0, 1, SYSDATETIMEOFFSET()
            FROM (VALUES (@owner, @email), (@other, @otherEmail), (@admin, @adminEmail), (@outsider, @outsideEmail)) p(Id, Email);
            INSERT dbo.Entities (Id, UserId, Type, Name, Slug, IsActive, CreatedAt)
            SELECT NEWID(), Id, 'Business', 'Fixture', 'fixture', 1, SYSDATETIMEOFFSET()
            FROM dbo.UserProfiles WHERE TenantId = @tenant;
            INSERT dbo.EntityRoles (Id, EntityId, ContactId, RoleType, IsSignatory, IsPrimary, SortOrder)
            SELECT NEWID(), Id, NEWID(), 'Owner', 0, 0, 0 FROM dbo.Entities WHERE UserId IN (@owner, @other, @admin, @outsider);
            COMMIT;
            """);
        await seed.ExecuteNonQueryAsync();
    }

    private async Task AssertOwnershipLockedAsync(SqlConnection db, SqlConnection writer, Func<Task> cleanup)
    {
        await using var block = (SqlTransaction)await db.BeginTransactionAsync();
        await using var hold = new SqlCommand("SELECT COUNT(*) FROM dbo.Entities WITH (TABLOCKX, HOLDLOCK);", db, block);
        await hold.ExecuteScalarAsync();
        var pending = cleanup();
        try
        {
            // Wait for this connection to block the actual DELETE, not an arbitrary scheduling delay.
            await using var observe = new SqlCommand("""
                SELECT COUNT(*) FROM sys.dm_exec_requests
                WHERE database_id = DB_ID() AND blocking_session_id = @@SPID AND command = 'DELETE';
                """, db, block);
            using var deadline = new CancellationTokenSource(BlockDeadline);
            while ((int)(await observe.ExecuteScalarAsync(deadline.Token))! != 1)
            {
                pending.IsCompleted.Should().BeFalse("the DELETE should be blocked");
                await Task.Delay(PollInterval, deadline.Token);
            }

            Func<Task> change = () => ExecuteAsync(writer, BOUNDED_CONFLICT);
            (await change.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(LOCK_TIMEOUT);
        }
        finally
        {
            await block.RollbackAsync();
            await pending;
        }
    }

    private static async Task AssertConflictAsync(SqlConnection db, Func<Task> cleanup)
    {
        var before = await SnapshotAsync(db);
        (await cleanup.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(EntityTestDataCleanup.OwnershipConflict);
        (await SnapshotAsync(db)).Should().BeEquivalentTo(before);
    }

    private sealed record Row(Guid User, Guid Tenant, string Email, Guid? Entity, Guid? Role);

    private static async Task<List<Row>> SnapshotAsync(SqlConnection db)
    {
        var result = new List<Row>();
        await using var query = new SqlCommand("""
            SELECT p.Id, p.TenantId, p.Email, e.Id, r.Id FROM dbo.UserProfiles p
            FULL JOIN dbo.Entities e ON e.UserId = p.Id
            FULL JOIN dbo.EntityRoles r ON r.EntityId = e.Id;
            """, db);
        await using var rows = await query.ExecuteReaderAsync();
        while (await rows.ReadAsync())
            result.Add(new Row(rows.GetGuid(0), rows.GetGuid(1), rows.GetString(2),
                await rows.IsDBNullAsync(3) ? null : rows.GetGuid(3),
                await rows.IsDBNullAsync(4) ? null : rows.GetGuid(4)));
        return result;
    }

    private async Task ExecuteAsync(SqlConnection db, string sql)
    {
        await using var command = Command(db, sql);
        await command.ExecuteNonQueryAsync();
    }

    private SqlCommand Command(SqlConnection db, string sql)
    {
        var command = new SqlCommand(sql, db);
        command.Parameters.Add("@owner", SqlDbType.UniqueIdentifier).Value = Owner;
        command.Parameters.Add("@other", SqlDbType.UniqueIdentifier).Value = Other;
        command.Parameters.Add("@admin", SqlDbType.UniqueIdentifier).Value = Admin;
        command.Parameters.Add("@outsider", SqlDbType.UniqueIdentifier).Value = outsider;
        command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = tenant;
        command.Parameters.Add("@email", SqlDbType.NVarChar, EMAIL_LENGTH).Value = OwnerEmail;
        command.Parameters.Add("@otherEmail", SqlDbType.NVarChar, EMAIL_LENGTH).Value = OtherEmail;
        command.Parameters.Add("@adminEmail", SqlDbType.NVarChar, EMAIL_LENGTH).Value = TestAuthHelper.LocalAdminEmail;
        command.Parameters.Add("@outsideEmail", SqlDbType.NVarChar, EMAIL_LENGTH).Value = "outside@example.test";
        return command;
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ScratchSqlTheoryAttribute : TheoryAttribute
{
    public ScratchSqlTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable(EntityTestDataCleanup.ScratchHostKey) is null)
            Skip = $"Requires an isolated SQL instance. See {EntityTestDataCleanup.ScratchHostKey} in the IntegrationTests README.";
    }
}
