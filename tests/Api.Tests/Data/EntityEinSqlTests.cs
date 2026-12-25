using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Business;
using RajFinancial.Shared.Contracts.Entities.Trust;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using EntityServiceImpl = RajFinancial.Api.Services.EntityService.EntityService;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Data;

/// <summary>
///     The ProtectEntityEin migration, the script for late EINs and the entity service together, on SQL
///     Server. "The earlier version" is an API version that reads and writes the EIN as <c>Ein</c> in the
///     metadata JSON. Every test has its own database. All numbers are synthetic.
/// </summary>
public sealed partial class EntityEinSqlTests : IAsyncLifetime
{
    private const string BEFORE_PROTECTED_EIN = "20261224074829_AddAssetNameIndex";
    private const string LATE_EINS_SCRIPT = "scripts/sql/copy-late-entity-eins.sql";
    private const string DOCUMENT = "docs/features/12-entity-structure.md";
    private const string DOCUMENT_SECTION = "Reverting ProtectEntityEin";
    private const int MIGRATION_STOPPED = 50000;
    private const int NOT_JSON = 50001;
    private const int NOT_REMOVED = 50003;

    private const string FIRST_EIN = "00-0001111";
    private const string LATE_EIN = "00-0002222";
    private const string NEW_EIN = "00-0003333";

    private readonly SqlServerTestDatabase database = new();
    private readonly Guid ownerId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await database.InitializeAsync();
        if (SqlServerFactAttribute.SkipReason is not null)
            return;

        await using var db = database.NewContext();
        db.UserProfiles.Add(new UserProfileEntity { Id = ownerId, Email = $"{ownerId:N}@example.test", DisplayName = "Test Owner" });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => database.DisposeAsync();

    /// <summary>
    ///     Values whose visible part is easy to get wrong: escapes, short values and every kind of white
    ///     space that <see cref="string.Trim()"/> removes.
    /// </summary>
    private static readonly string[] UnusualValues =
    [
        FIRST_EIN, "000001111", """00 "\/ 1111""", "0001111", " 0001111 ", "0001111\t", "\t0001111\r\n", "\t00-0001111\t",
        .. Enumerable.Range(char.MinValue, char.MaxValue).Select(i => (char)i).Where(char.IsWhiteSpace)
            .SelectMany(space => new[] { $"0001111{space}", $"{space}00-0001111{space}" })
    ];

    private static readonly string[] BlankValues = [string.Empty, "   ", "\t", " \t\r\n\u00A0\u3000"];

    [SqlServerFact]
    public async Task Up_moves_every_EIN_and_Down_and_Up_again_lose_nothing()
    {
        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        var eins = new Dictionary<Guid, string>();
        foreach (var (value, index) in UnusualValues.Select((value, index) => (value, index)))
            eins[await InsertAsync(index % 2 == 0 ? EntityType.Business : EntityType.Trust, value)] = value;
        var blanks = new List<Guid>();
        foreach (var value in BlankValues)
            blanks.Add(await InsertAsync(EntityType.Business, value));
        blanks.Add(await InsertAsync(EntityType.Trust, ein: null));
        blanks.Add(await InsertWithMetadataAsync(EntityType.Business, null, ein: null));
        blanks.Add(await InsertWithMetadataAsync(EntityType.Personal, null, ein: null));

        await database.MigrateToAsync(null);
        var moved = await ReadAsync();
        foreach (var (id, ein) in eins)
            ShouldBeProtected(moved[id], ein);
        foreach (var id in blanks)
            moved[id].Should().BeEquivalentTo(new { ProtectedValues = (string?)null, Suffixes = (string?)null, Ein = (string?)null });

        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        var restored = await ReadAsync(withProtectedValues: false);
        eins.Should().OnlyContain(row => restored[row.Key].Ein == row.Value);
        blanks.Should().OnlyContain(id => restored[id].Ein == null);
        restored.Values.Should().OnlyContain(row => row.Metadata == null || row.Metadata.Contains("Sample"), "the rest of the metadata stays");

        await database.MigrateToAsync(null);
        (await ReadAsync()).Should().BeEquivalentTo(moved);
    }

    [SqlServerFact]
    public async Task The_idempotent_script_that_a_release_runs_moves_an_EIN_and_can_be_repeated()
    {
        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        var id = await InsertAsync(EntityType.Business, FIRST_EIN);
        string script;
        await using (var db = database.NewContext())
            script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);

        for (var run = 0; run < 2; run++)
        {
            await using var connection = await database.OpenConnectionAsync();
            foreach (var batch in BatchSeparator().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch)))
            {
                await using var command = new SqlCommand(batch, connection);
                await command.ExecuteNonQueryAsync();
            }

            ShouldBeProtected((await ReadAsync())[id], FIRST_EIN);
        }
    }

    [SqlServerFact]
    public async Task Up_stops_when_the_key_is_stored_twice()
    {
        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        var twice = $$"""{"EntityFormationType":0,"Ein":"{{FIRST_EIN}}","Industry":"Sample","Ein":"{{LATE_EIN}}"}""";
        var id = await InsertWithMetadataAsync(EntityType.Business, twice, ein: null);

        await ShouldStopAsync(() => database.MigrateToAsync(null), MIGRATION_STOPPED);

        (await ReadAsync(withProtectedValues: false))[id].Metadata.Should().Be(twice);
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task Saving_the_metadata_moves_a_late_EIN(EntityType type)
    {
        var id = await InsertAsync(type, LATE_EIN);

        var saved = await SaveMetadataAsync(id, type);

        saved.Sensitive.Ein.Masked.Should().Be("••••2222");
        ShouldNotShowAnEin(saved);
        var row = (await ReadAsync())[id];
        ShouldBeProtected(row, LATE_EIN);
        row.Metadata.Should().Contain("Changed");
        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = 0, ToReview = Array.Empty<Guid>() });
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task Saving_the_metadata_keeps_a_late_EIN_that_differs_for_the_script_to_report(EntityType type)
    {
        var id = await InsertAsync(type, LATE_EIN, protectedEin: FIRST_EIN);

        var saved = await SaveMetadataAsync(id, type);

        saved.Sensitive.Ein.Masked.Should().Be("••••1111");
        ShouldNotShowAnEin(saved);
        var row = (await ReadAsync())[id];
        row.Should().BeEquivalentTo(new { ProtectedValues = Json(FIRST_EIN), Ein = LATE_EIN });
        row.Metadata.Should().Contain("Changed");
        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = 1, ToReview = new[] { id } });
    }

    [SqlServerFact]
    public async Task Saving_the_metadata_drops_a_late_EIN_that_is_blank_or_already_protected()
    {
        var same = await InsertAsync(EntityType.Business, FIRST_EIN, protectedEin: FIRST_EIN);
        var blank = await InsertAsync(EntityType.Business, " \t", protectedEin: FIRST_EIN);
        var onlyBlank = await InsertAsync(EntityType.Business, " \t");

        foreach (var id in new[] { same, blank, onlyBlank })
            await SaveMetadataAsync(id, EntityType.Business);

        var rows = await ReadAsync();
        ShouldBeProtected(rows[same], FIRST_EIN);
        ShouldBeProtected(rows[blank], FIRST_EIN);
        rows[onlyBlank].Should().BeEquivalentTo(new { ProtectedValues = (string?)null, Ein = (string?)null });
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task A_cleared_EIN_is_not_restored_by_the_script(EntityType type)
    {
        var late = await InsertAsync(type, LATE_EIN);
        var both = await InsertAsync(type, LATE_EIN, protectedEin: FIRST_EIN);

        foreach (var id in new[] { late, both })
            (await ChangeEinAsync(id, SensitiveFieldOperation.Clear)).Sensitive.Ein.HasValue.Should().BeFalse();

        (await RunScriptAsync()).Found.Should().Be(0);
        (await ReadAsync()).Values.Should().OnlyContain(row => row.ProtectedValues == null && row.Suffixes == null && row.Ein == null)
            .And.OnlyContain(row => row.Metadata!.Contains("Sample"));
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task Clearing_an_EIN_is_refused_when_the_script_copies_it_first(EntityType type)
    {
        var id = await InsertAsync(type, LATE_EIN);

        await ShouldBeStaleAsync(() => ChangeEinAsync(id, SensitiveFieldOperation.Clear, beforeSave: RunScriptAsync));

        ShouldBeProtected((await ReadAsync())[id], LATE_EIN);
        (await ChangeEinAsync(id, SensitiveFieldOperation.Clear)).Sensitive.Ein.HasValue.Should().BeFalse();
        (await ReadAsync())[id].Should().BeEquivalentTo(
            new { ProtectedValues = (string?)null, Suffixes = (string?)null, Ein = (string?)null });
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task Saving_the_metadata_does_not_bring_back_an_EIN_cleared_in_between(EntityType type)
    {
        var id = await InsertAsync(type, LATE_EIN);

        await ShouldBeStaleAsync(() => SaveMetadataAsync(
            id, type, beforeSave: () => ChangeEinAsync(id, SensitiveFieldOperation.Clear)));

        var row = (await ReadAsync())[id];
        row.Should().BeEquivalentTo(new { ProtectedValues = (string?)null, Suffixes = (string?)null, Ein = (string?)null });
        row.Metadata.Should().Contain("Sample");
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task A_replaced_EIN_is_not_undone_by_the_script_or_by_Down(EntityType type)
    {
        var late = await InsertAsync(type, LATE_EIN);
        var both = await InsertAsync(type, LATE_EIN, protectedEin: FIRST_EIN);
        await ChangeEinAsync(late, SensitiveFieldOperation.Replace, NEW_EIN);
        await ChangeEinAsync(both, SensitiveFieldOperation.Replace, NEW_EIN);

        (await RunScriptAsync()).Found.Should().Be(0);
        foreach (var row in (await ReadAsync()).Values)
            ShouldBeProtected(row, NEW_EIN);

        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        (await ReadAsync(withProtectedValues: false)).Values.Should().OnlyContain(row => row.Ein == NEW_EIN);
    }

    [SqlServerFact]
    public async Task The_script_copies_late_EINs_once_and_lists_the_others_each_time()
    {
        var copied = new Dictionary<Guid, string>();
        foreach (var value in UnusualValues)
            copied[await InsertAsync(EntityType.Business, value)] = value;
        copied[await InsertAsync(EntityType.Trust, FIRST_EIN, protectedEin: FIRST_EIN)] = FIRST_EIN;
        var differs = await InsertAsync(EntityType.Trust, LATE_EIN, protectedEin: FIRST_EIN);
        var untouched = new List<Guid> { differs, await InsertAsync(EntityType.Business, ein: null, protectedEin: FIRST_EIN) };
        foreach (var value in BlankValues)
            untouched.Add(await InsertAsync(EntityType.Business, value));
        var before = await ReadAsync();

        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = copied.Count + 1, ToReview = new[] { differs } });
        var after = await ReadAsync();
        foreach (var (id, ein) in copied)
            ShouldBeProtected(after[id], ein);
        untouched.Should().OnlyContain(id => after[id] == before[id]);

        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = 1, ToReview = new[] { differs } });
        (await ReadAsync()).Should().BeEquivalentTo(after);
    }

    [SqlServerFact]
    public async Task The_script_changes_nothing_when_a_key_is_stored_twice()
    {
        var late = await InsertAsync(EntityType.Trust, LATE_EIN);
        var twice = await InsertWithMetadataAsync(EntityType.Business,
            $$"""{"EntityFormationType":0,"Ein":"{{FIRST_EIN}}","Industry":"Sample","Ein":"{{LATE_EIN}}"}""", ein: null);
        var before = await ReadAsync();

        await ShouldStopAsync(RunScriptAsync, NOT_REMOVED);

        (await ReadAsync()).Should().BeEquivalentTo(before);
        before[late].Ein.Should().Be(LATE_EIN);

        // As documented: the first of the two can be removed by hand.
        (await QueryIdsAsync(DocumentedSql("stored twice"))).Should().Equal(twice);
        await ExecuteAsync("UPDATE [Entities] SET [Business] = JSON_MODIFY([Business], '$.Ein', NULL) WHERE [Id] = @id", ("@id", twice));
        (await QueryIdsAsync(DocumentedSql("stored twice"))).Should().BeEmpty();
        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = 2, ToReview = Array.Empty<Guid>() });
        ShouldBeProtected((await ReadAsync())[twice], LATE_EIN);
    }

    [SqlServerFact]
    public async Task The_script_changes_nothing_when_a_stored_value_is_not_JSON()
    {
        await InsertAsync(EntityType.Business, LATE_EIN);
        var encrypted = await InsertAsync(EntityType.Business, LATE_EIN);
        await ExecuteAsync("UPDATE [Entities] SET [ProtectedValues] = N'encrypted' WHERE [Id] = @id", ("@id", encrypted));
        var before = await ReadAsync();

        await ShouldStopAsync(RunScriptAsync, NOT_JSON);

        (await ReadAsync()).Should().BeEquivalentTo(before);
    }

    [SqlServerFact]
    public async Task Down_stops_while_a_late_EIN_differs_and_works_once_that_is_resolved()
    {
        var differs = await InsertAsync(EntityType.Business, LATE_EIN, protectedEin: FIRST_EIN);
        var late = await InsertAsync(EntityType.Trust, LATE_EIN);
        var same = await InsertAsync(EntityType.Trust, FIRST_EIN, protectedEin: FIRST_EIN);
        var before = await ReadAsync();

        await ShouldStopAsync(() => database.MigrateToAsync(BEFORE_PROTECTED_EIN), MIGRATION_STOPPED, DOCUMENT_SECTION);
        (await ReadAsync()).Should().BeEquivalentTo(before);

        // The stopped revert had already reverted the later migrations, which the service needs.
        await database.MigrateToAsync(null);
        await ChangeEinAsync(differs, SensitiveFieldOperation.Replace, NEW_EIN);
        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);

        var after = await ReadAsync(withProtectedValues: false);
        after.ToDictionary(row => row.Key, row => row.Value.Ein).Should().BeEquivalentTo(
            new Dictionary<Guid, string?> { [differs] = NEW_EIN, [late] = LATE_EIN, [same] = FIRST_EIN });
    }

    [SqlServerFact]
    public async Task Down_stops_while_an_EIN_has_no_metadata_and_the_documented_query_lists_it()
    {
        var business = await InsertWithMetadataAsync(EntityType.Business, null, ein: null, protectedEin: FIRST_EIN);
        var trust = await InsertWithMetadataAsync(EntityType.Trust, null, ein: null, protectedEin: LATE_EIN);
        await InsertAsync(EntityType.Business, ein: null, protectedEin: FIRST_EIN);
        await InsertWithMetadataAsync(EntityType.Business, null, ein: null);
        var before = await ReadAsync();

        await ShouldStopAsync(() => database.MigrateToAsync(BEFORE_PROTECTED_EIN), MIGRATION_STOPPED, DOCUMENT_SECTION);
        (await ReadAsync()).Should().BeEquivalentTo(before);
        (await QueryIdsAsync(DocumentedSql("no metadata"))).Should().BeEquivalentTo([business, trust]);

        // The stopped revert had already reverted the later migrations, which the service needs.
        await database.MigrateToAsync(null);
        await SaveMetadataAsync(business, EntityType.Business);
        await SaveMetadataAsync(trust, EntityType.Trust);
        (await QueryIdsAsync(DocumentedSql("no metadata"))).Should().BeEmpty();
        await database.MigrateToAsync(BEFORE_PROTECTED_EIN);
        var after = await ReadAsync(withProtectedValues: false);
        after[business].Ein.Should().Be(FIRST_EIN);
        after[trust].Ein.Should().Be(LATE_EIN);
    }

    [SqlServerFact]
    public async Task Down_waits_for_a_write_in_progress_and_then_sees_it()
    {
        // As on Azure SQL, where a reader does not wait for a writer.
        await ExecuteAsync("ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE");
        var id = await InsertAsync(EntityType.Business, ein: null, protectedEin: FIRST_EIN);

        await using var writer = await database.OpenConnectionAsync();
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using var write = new SqlCommand(
            "UPDATE [Entities] SET [Business] = JSON_MODIFY([Business], '$.Ein', @ein) WHERE [Id] = @id", writer, transaction);
        write.Parameters.AddWithValue("@ein", LATE_EIN);
        write.Parameters.AddWithValue("@id", id);
        await write.ExecuteNonQueryAsync();

        var down = Task.Run(() => database.MigrateToAsync(BEFORE_PROTECTED_EIN));
        await WaitUntilBlockedByAsync(writer.ServerProcessId, down);
        await transaction.CommitAsync();

        await ShouldStopAsync(() => down, MIGRATION_STOPPED, DOCUMENT_SECTION);
        (await ReadAsync())[id].Should().BeEquivalentTo(new { ProtectedValues = Json(FIRST_EIN), Ein = LATE_EIN });
    }

    [SqlServerTheory]
    [InlineData(EntityType.Business)]
    [InlineData(EntityType.Trust)]
    public async Task A_listed_entity_can_be_resolved_with_the_documented_statements(EntityType type)
    {
        var keepProtected = await InsertAsync(type, LATE_EIN, protectedEin: FIRST_EIN);
        var keepLate = await InsertAsync(type, LATE_EIN, protectedEin: FIRST_EIN);

        (await QueryIdsAsync(DocumentedSql("two different"))).Should().BeEquivalentTo([keepProtected, keepLate]);
        (await ExecuteAsync(DocumentedSql("keep the protected"), ("@id", keepProtected))).Should().Be(1);
        (await ExecuteAsync(DocumentedSql("keep the late"), ("@id", keepLate))).Should().Be(1);
        (await QueryIdsAsync(DocumentedSql("two different"))).Should().BeEmpty();
        (await RunScriptAsync()).Should().BeEquivalentTo(new { Found = 1, ToReview = Array.Empty<Guid>() });

        var rows = await ReadAsync();
        ShouldBeProtected(rows[keepProtected], FIRST_EIN);
        ShouldBeProtected(rows[keepLate], LATE_EIN);
    }

    private static void ShouldBeProtected(Row row, string ein)
    {
        var values = SensitiveValueSet.FromJson(row.ProtectedValues);
        values.Ein.Should().Be(ein);
        SensitiveValueSet.FromJson(row.Suffixes).Should().BeEquivalentTo(
            SensitiveValueMask.ToSuffixes(values), "the visible part of '{0}' must follow the application's rule", ein);
        row.Ein.Should().BeNull();
    }

    private static void ShouldNotShowAnEin(EntityDto response) =>
        JsonSerializer.Serialize(response).Should().NotContain(FIRST_EIN).And.NotContain(LATE_EIN);

    private static async Task ShouldStopAsync(Func<Task> run, int number, string message = " ")
    {
        var error = (await run.Should().ThrowAsync<SqlException>()).Which;
        error.Number.Should().Be(number);
        error.Message.Should().Contain(message).And.NotContain("00-000", "an error never shows an EIN");
    }

    private static async Task ShouldBeStaleAsync(Func<Task> change) =>
        (await change.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.VersionStale);

    /// <param name="beforeSave">Runs between the read and the save.</param>
    private Task<EntityDto> SaveMetadataAsync(Guid id, EntityType type, Func<Task>? beforeSave = null) => UpdateAsync(id, new UpdateEntityRequest
    {
        Name = "Saved",
        Business = type == EntityType.Business ? new BusinessEntityMetadata { Industry = "Changed" } : null,
        Trust = type == EntityType.Trust
            ? new TrustEntityMetadata { Category = TrustCategory.Revocable, Jurisdiction = "Changed" }
            : null
    }, beforeSave);

    /// <inheritdoc cref="SaveMetadataAsync" path="/param"/>
    private Task<EntityDto> ChangeEinAsync(
        Guid id, SensitiveFieldOperation operation, string? value = null, Func<Task>? beforeSave = null) =>
        UpdateAsync(id, new UpdateEntityRequest
        {
            Name = "Saved",
            Sensitive = new EntitySensitiveChanges { Ein = new SensitiveFieldChange { Op = operation, Value = value } }
        }, beforeSave);

    private async Task<EntityDto> UpdateAsync(Guid id, UpdateEntityRequest request, Func<Task>? beforeSave)
    {
        var authorization = new Mock<IAuthorizationService>();
        authorization.Setup(a => a.CheckAccessAsync(ownerId, ownerId, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Full));
        await using var db = database.NewContext(beforeSave);
        var service = new EntityServiceImpl(db, authorization.Object, Mock.Of<IContactResolver>(),
            new EntitySensitiveValues(new UnencryptedSensitiveValueProtector()), NullLogger<EntityServiceImpl>.Instance);
        return await service.UpdateEntityAsync(ownerId, id, request, db.EntityVersion(id));
    }

    private Task<Guid> InsertAsync(EntityType type, string? ein, string? protectedEin = null) =>
        InsertWithMetadataAsync(type, type == EntityType.Business
            ? """{"EntityFormationType":0,"Industry":"Sample"}"""
            : """{"Category":0,"CreationMethod":0,"DistributionRule":0,"Features":0,"Goal":0,"Jurisdiction":"Sample","TaxStatus":0,"Type":0}""",
            ein, protectedEin);

    /// <summary>Adds an entity as the earlier version stores it, with a protected EIN if one is given.</summary>
    private async Task<Guid> InsertWithMetadataAsync(EntityType type, string? metadata, string? ein, string? protectedEin = null)
    {
        var id = Guid.NewGuid();
        var stored = ein is null ? "@metadata" : "JSON_MODIFY(@metadata, '$.Ein', @ein)";
        await ExecuteAsync(
            $"""
            INSERT INTO [Entities] ([Id], [UserId], [Type], [Name], [Slug], [IsActive], [CreatedAt], [Business], [Trust])
            VALUES (@id, @owner, @type, N'Sample', @slug, 1, SYSDATETIMEOFFSET(),
                CASE WHEN @type = N'Business' THEN {stored} END,
                CASE WHEN @type = N'Trust' THEN {stored} END)
            """,
            ("@id", id), ("@owner", ownerId), ("@type", type.ToString()), ("@slug", id.ToString("N")),
            ("@metadata", metadata), ("@ein", ein));
        if (protectedEin is not null)
        {
            await ExecuteAsync(
                "UPDATE [Entities] SET [ProtectedValues] = @values, [ProtectedValueSuffixes] = @suffixes WHERE [Id] = @id",
                ("@id", id), ("@values", Json(protectedEin)), ("@suffixes", Json(protectedEin[^4..])));
        }

        return id;
    }

    private static string Json(string ein) => $$"""{"ein":"{{ein}}"}""";

    private async Task<Dictionary<Guid, Row>> ReadAsync(bool withProtectedValues = true)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"""
             SELECT [Id], COALESCE([Business], [Trust]),
                 (SELECT TOP (1) [value] FROM OPENJSON(COALESCE([Business], [Trust])) WHERE [key] = N'Ein'),
                 {(withProtectedValues ? "[ProtectedValues], [ProtectedValueSuffixes]" : "NULL, NULL")}
             FROM [Entities]
             """;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new Dictionary<Guid, Row>();
        while (await reader.ReadAsync())
            rows[reader.GetGuid(0)] = new Row(Text(reader, 1), Text(reader, 2), Text(reader, 3), Text(reader, 4));
        return rows;
    }

    private static string? Text(SqlDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private async Task<ScriptResult> RunScriptAsync()
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = await File.ReadAllTextAsync(Path.Join(FindRepositoryRoot(), LATE_EINS_SCRIPT));
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        var (found, toReview) = (reader.GetInt32(0), reader.GetInt32(1));
        await reader.NextResultAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync())
            ids.Add(reader.GetGuid(0));

        ids.Should().HaveCount(toReview);
        return new ScriptResult(found, [.. ids]);
    }

    private async Task<Guid[]> QueryIdsAsync(string sql)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync())
            ids.Add(reader.GetGuid(0));
        return [.. ids];
    }

    private async Task<int> ExecuteAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            if (value is null)
                parameter.SqlDbType = SqlDbType.NVarChar;
        }

        return await command.ExecuteNonQueryAsync();
    }

    private async Task WaitUntilBlockedByAsync(int blocker, Task blocked)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE [blocking_session_id] = @blocker AND [database_id] = DB_ID()", connection);
        command.Parameters.AddWithValue("@blocker", blocker);
        for (var attempt = 0; attempt < 200 && !blocked.IsCompleted; attempt++)
        {
            if ((int)(await command.ExecuteScalarAsync())! > 0)
                return;

            await Task.Delay(50);
        }

        await blocked.WaitAsync(TimeSpan.Zero);
        throw new InvalidOperationException("The migration finished without waiting for the write.");
    }

    /// <summary>The SQL block of the feature document whose first line is the comment <c>-- name</c>.</summary>
    private static string DocumentedSql(string name)
    {
        var document = File.ReadAllText(Path.Join(FindRepositoryRoot(), DOCUMENT));
        return document.Split("```").Single(block => block.StartsWith("sql", StringComparison.Ordinal)
            && block.Split('\n')[1].Contains(name, StringComparison.Ordinal))["sql".Length..];
    }

    [GeneratedRegex(@"^GO\s*$", RegexOptions.Multiline)]
    private static partial Regex BatchSeparator();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Join(directory.FullName, LATE_EINS_SCRIPT)))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException($"{LATE_EINS_SCRIPT} was not found.");
    }

    private sealed record Row(string? Metadata, string? Ein, string? ProtectedValues, string? Suffixes);

    private sealed record ScriptResult(int Found, Guid[] ToReview);
}
