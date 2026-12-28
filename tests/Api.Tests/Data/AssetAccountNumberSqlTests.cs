using System.Data;
using System.Text;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Data;

/// <summary>
///     The SQL that moves account numbers between the earlier AccountNumber column and ProtectedValues,
///     on SQL Server. "The earlier version" is an API version that reads and writes only AccountNumber.
///     All values are synthetic.
/// </summary>
public sealed class AssetAccountNumberSqlTests(SqlServerTestDatabase database) : IClassFixture<SqlServerTestDatabase>
{
    private const string BEFORE_PROTECTED_VALUES = "20260514024732_AddUserProfileSubscriptionTier";
    private const string LATE_NUMBERS_SCRIPT = "scripts/sql/copy-late-asset-account-numbers.sql";
    private const string COUNT_SCRIPT = "scripts/sql/count-late-asset-account-numbers.sql";
    private const int NOT_JSON_ERROR = 50001;

    private readonly Guid ownerId = Guid.NewGuid();

    /// <summary>The number before the migration, what happens after it, and the number after Down.</summary>
    private static readonly (string Name, string? Before, string? Change, string? Expected)[] DownCases =
    [
        ("Untouched", "TEST-OLD-0001", null, "TEST-OLD-0001"),
        ("Characters that JSON escapes", """TEST "\/ 02""", null, """TEST "\/ 02"""),
        ("Never had a number", null, null, null),
        ("Only spaces", "   ", null, "   "),
        ("Changed by the earlier version", "TEST-OLD-0003", "[AccountNumber] = N'TEST-NEW-0003'", "TEST-NEW-0003"),
        ("Added by the earlier version", null, "[AccountNumber] = N'TEST-NEW-0004'", "TEST-NEW-0004"),
        ("Replaced by this version", "TEST-OLD-0005",
            """[AccountNumber] = NULL, [ProtectedValues] = N'{"accountNumber":"TEST-NEW-0005"}'""", "TEST-NEW-0005"),
        ("Cleared by this version", "TEST-OLD-0006", "[AccountNumber] = NULL, [ProtectedValues] = NULL", null),

        // Down cannot tell these from a number that this version stored.
        ("Cleared by the earlier version", "TEST-OLD-0007", "[AccountNumber] = NULL", "TEST-OLD-0007"),
        ("Blanked by the earlier version", "TEST-OLD-0008", "[AccountNumber] = N''", "TEST-OLD-0008"),
        ("Overwritten with spaces by the earlier version", "TEST-OLD-0009", "[AccountNumber] = N'   '", "TEST-OLD-0009"),
        ("Overwritten with a tab by the earlier version", "TEST-OLD-0010", "[AccountNumber] = NCHAR(9)", "TEST-OLD-0010")
    ];

    /// <summary>
    ///     A short and a long number next to each character that <see cref="string.Trim()"/> removes, and
    ///     a number with that character inside, which Trim keeps.
    /// </summary>
    private static readonly string[] PaddedNumbers =
    [
        .. Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(code => (char)code).Where(char.IsWhiteSpace)
            .SelectMany(space => new[]
            {
                $"{space}1234", $"1234{space}{space}{space}{space}", $"{space}TEST-1234{space}", $"TEST-1{space}34"
            }),
        "\t \u00A01234\u00A0 \t"
    ];

    private static readonly string[] BlankNumbers = [string.Empty, "   ", "\t", "\u00A0", " \t\r\n\u00A0\u3000"];

    [SqlServerFact]
    public async Task Clearing_a_number_is_refused_when_the_script_copies_it_first()
    {
        await AddOwnerAsync();
        var id = Guid.NewGuid();
        await using (var db = database.NewContext())
        {
            db.Assets.Add(new Asset
            {
                Id = id, UserId = ownerId, Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1,
                CreatedAt = DateTimeOffset.UtcNow, LegacyAccountNumber = "TEST-NEW-0011"
            });
            await db.SaveChangesAsync();
        }

        var clear = async () =>
        {
            await using var db = database.NewContext(beforeSave: () => RunScriptAsync(LATE_NUMBERS_SCRIPT));
            var asset = await db.Assets.SingleAsync(a => a.Id == id);
            new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()).Apply(
                asset, new AssetSensitiveChanges { AccountNumber = new SensitiveFieldChange { Op = SensitiveFieldOperation.Clear } });
            await db.SaveChangesAsync();
        };

        await clear.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [SqlServerFact]
    public async Task Up_shows_no_more_of_a_padded_number_than_the_application()
    {
        await AddOwnerAsync();
        await database.MigrateToAsync(BEFORE_PROTECTED_VALUES);
        try
        {
            await InsertNumbersAsync([.. PaddedNumbers, .. BlankNumbers]);

            await database.MigrateToAsync(null);

            await ShouldFollowTheMaskAsync();
        }
        finally
        {
            await database.MigrateToAsync(null);
        }
    }

    [SqlServerFact]
    public async Task The_script_shows_no_more_of_a_padded_number_than_the_application()
    {
        await AddOwnerAsync();
        await InsertNumbersAsync([.. PaddedNumbers, .. BlankNumbers]);

        (await RunScriptAsync(COUNT_SCRIPT)).Should().Be(PaddedNumbers.Length);
        (await RunLateNumbersScriptAsync()).Should().Be(PaddedNumbers.Length);

        await ShouldFollowTheMaskAsync();
        (await RunLateNumbersScriptAsync()).Should().Be(0);
    }

    [SqlServerFact]
    public async Task Down_keeps_a_number_of_the_earlier_version_and_restores_the_others()
    {
        await AddOwnerAsync();
        await database.MigrateToAsync(BEFORE_PROTECTED_VALUES);
        try
        {
            foreach (var row in DownCases)
                await InsertAsync(row.Name, ("AccountNumber", row.Before));

            await database.MigrateToAsync(null);
            foreach (var row in DownCases.Where(row => row.Change is not null))
                (await ExecuteAsync($"UPDATE [Assets] SET {row.Change} WHERE [Name] = @name", ("@name", row.Name))).Should().Be(1);

            await database.MigrateToAsync(BEFORE_PROTECTED_VALUES);

            var numbers = await ReadAsync("AccountNumber");
            numbers.ToDictionary(row => row.Key, row => row.Value[0])
                .Should().BeEquivalentTo(DownCases.ToDictionary(row => row.Name, row => row.Expected));
        }
        finally
        {
            await database.MigrateToAsync(null);
        }
    }

    [SqlServerFact]
    public async Task The_script_copies_only_numbers_that_the_earlier_version_wrote()
    {
        await AddOwnerAsync();
        await InsertAsync("New number", ("AccountNumber", "TEST-NEW-0001"));
        await InsertAsync("Short number", ("AccountNumber", "TEST-2"));
        await InsertAsync("Changed number", ("AccountNumber", "TEST-NEW-0003"),
            ("ProtectedValues", """{"accountNumber":"TEST-OLD-0003","routingNumber":"123456780"}"""),
            ("ProtectedValueSuffixes", """{"accountNumber":"0003","routingNumber":"6780"}"""));
        await InsertAsync("Other details only", ("AccountNumber", "TEST \"\\ 0004"),
            ("ProtectedValues", """{"routingNumber":"123456780"}"""), ("ProtectedValueSuffixes", """{"routingNumber":"6780"}"""));
        await InsertAsync("Differs in case", ("AccountNumber", "TEST-new-0005"), Values("TEST-NEW-0005"), Suffixes("0005"));
        await InsertAsync("Differs in a trailing space", ("AccountNumber", "TEST-NEW-0006 "), Values("TEST-NEW-0006"), Suffixes("0006"));
        await InsertAsync("Same number", ("AccountNumber", "TEST-OLD-0007"), Values("TEST-OLD-0007"), Suffixes("0007"));
        await InsertAsync("Replaced by this version", Values("TEST-NEW-0008"), Suffixes("0008"));
        await InsertAsync("Blank", ("AccountNumber", string.Empty), Values("TEST-OLD-0009"), Suffixes("0009"));
        await InsertAsync("Only spaces", ("AccountNumber", "   "));
        await InsertAsync("No details");
        var before = await ReadAsync("AccountNumber", "ProtectedValues", "ProtectedValueSuffixes", "RowVersion");

        (await RunScriptAsync(COUNT_SCRIPT)).Should().Be(6);
        (await ReadAsync("AccountNumber", "ProtectedValues", "ProtectedValueSuffixes", "RowVersion"))
            .Should().BeEquivalentTo(before, "counting changes nothing");
        (await RunLateNumbersScriptAsync()).Should().Be(6);
        (await RunScriptAsync(COUNT_SCRIPT)).Should().Be(0);

        var after = await ReadAsync("AccountNumber", "ProtectedValues", "ProtectedValueSuffixes", "RowVersion");
        string[] copied =
            ["New number", "Short number", "Changed number", "Other details only", "Differs in case", "Differs in a trailing space"];
        foreach (var name in copied)
        {
            var values = SensitiveValueSet.FromJson(after[name][1]);
            values.AccountNumber.Should().Be(before[name][0], name);
            values.RoutingNumber.Should().Be(SensitiveValueSet.FromJson(before[name][1]).RoutingNumber, name);
            SensitiveValueSet.FromJson(after[name][2]).Should().BeEquivalentTo(
                SensitiveValueMask.ToSuffixes(values), "the visible part of '{0}' must follow the application's rule", name);
            after[name][0].Should().Be(before[name][0], "the earlier column is only read");
        }

        after.Where(row => !copied.Contains(row.Key)).Should().BeEquivalentTo(
            before.Where(row => !copied.Contains(row.Key)), "the script must not touch the other rows");

        (await RunLateNumbersScriptAsync()).Should().Be(0);
        (await ReadAsync("AccountNumber", "ProtectedValues", "ProtectedValueSuffixes", "RowVersion"))
            .Should().BeEquivalentTo(after, "a second run changes nothing");
    }

    [SqlServerFact]
    public async Task The_script_copies_nothing_when_a_stored_value_is_not_JSON()
    {
        await AddOwnerAsync();
        await InsertAsync("New number", ("AccountNumber", "TEST-NEW-0001"));
        await InsertAsync("Not JSON", ("AccountNumber", "TEST-NEW-0002"), ("ProtectedValues", "encrypted"));

        var run = RunLateNumbersScriptAsync;

        var error = (await run.Should().ThrowAsync<SqlException>()).Which;
        error.Number.Should().Be(NOT_JSON_ERROR);
        error.Message.Should().NotContain("TEST-");
        (await ReadAsync("ProtectedValues"))["New number"][0].Should().BeNull();
    }

    private static (string, string?) Values(string number) => ("ProtectedValues", $$"""{"accountNumber":"{{number}}"}""");

    private static (string, string?) Suffixes(string suffix) => ("ProtectedValueSuffixes", $$"""{"accountNumber":"{{suffix}}"}""");

    private async Task InsertNumbersAsync(string[] numbers)
    {
        foreach (var (number, index) in numbers.Select((number, index) => (number, index)))
            await InsertAsync($"Number {index}", ("AccountNumber", number));
    }

    /// <summary>Checks the rows of <see cref="PaddedNumbers"/> and <see cref="BlankNumbers"/>.</summary>
    private async Task ShouldFollowTheMaskAsync()
    {
        var rows = await ReadAsync("AccountNumber", "ProtectedValues", "ProtectedValueSuffixes");

        rows.Should().HaveCount(PaddedNumbers.Length + BlankNumbers.Length);
        foreach (var row in rows.Values)
        {
            var values = SensitiveValueSet.FromJson(row[1]);
            values.AccountNumber.Should().Be(string.IsNullOrWhiteSpace(row[0]) ? null : row[0]);
            SensitiveValueSet.FromJson(row[2]).Should().BeEquivalentTo(
                SensitiveValueMask.ToSuffixes(values), "the number has the characters {0}", Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(row[0]!)));
        }
    }

    private Task<int> RunLateNumbersScriptAsync() => RunScriptAsync(LATE_NUMBERS_SCRIPT);

    private async Task<int> RunScriptAsync(string script)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = await File.ReadAllTextAsync(Path.Join(FindRepositoryRoot(), script));
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task AddOwnerAsync()
    {
        // The tests of this class share the database, and the script reads every row.
        await ExecuteAsync("DELETE FROM [Assets]");
        await using var db = database.NewContext();
        db.UserProfiles.Add(new UserProfileEntity { Id = ownerId, Email = $"{ownerId:N}@example.test", DisplayName = "Test Owner" });
        await db.SaveChangesAsync();
    }

    private async Task InsertAsync(string name, params (string Column, string? Value)[] values)
    {
        var columns = string.Concat(values.Select(value => $", [{value.Column}]"));
        var parameters = string.Concat(values.Select(value => $", @{value.Column}"));
        await ExecuteAsync(
            $"""
             INSERT INTO [Assets] ([Id], [UserId], [Name], [Type], [CurrentValue], [IsDisposed], [CreatedAt], [AssetDiscriminator]{columns})
             VALUES (NEWID(), @owner, @name, N'BankAccount', 1, 0, SYSDATETIMEOFFSET(), N'Asset'{parameters})
             """,
            [("@owner", ownerId), ("@name", name), .. values.Select(value => ($"@{value.Column}", (object?)value.Value))]);
    }

    private async Task<int> ExecuteAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>The columns of every asset by its name, as text.</summary>
    private async Task<Dictionary<string, string?[]>> ReadAsync(params string[] columns)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT [Name], {string.Join(", ", columns.Select(column => $"[{column}]"))} FROM [Assets]";
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess);
        var rows = new Dictionary<string, string?[]>();
        while (await reader.ReadAsync())
        {
            var name = reader.GetString(0);
            rows[name] = [.. Enumerable.Range(1, columns.Length).Select(i => AsText(reader.GetValue(i)))];
        }

        return rows;
    }

    private static string? AsText(object value) => value switch
    {
        DBNull => null,
        byte[] bytes => Convert.ToHexString(bytes),
        _ => value.ToString()
    };

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Join(directory.FullName, LATE_NUMBERS_SCRIPT)))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException($"{LATE_NUMBERS_SCRIPT} was not found.");
    }
}
