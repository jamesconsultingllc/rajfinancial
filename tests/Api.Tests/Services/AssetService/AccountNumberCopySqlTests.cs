using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RajFinancial.Api.Data.Migrations;
using RajFinancial.Api.Services.AssetService.Sensitive;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     The migration and the catch-up script compute the visible part of an account number in SQL. It
///     must follow the same limits, and trim the same characters, as <see cref="SensitiveValueMask"/>.
/// </summary>
public class AccountNumberCopySqlTests
{
    private const string SCRIPT = "../../../../scripts/sql/copy-late-asset-account-numbers.sql";
    private const string COUNT_SCRIPT = "../../../../scripts/sql/count-late-asset-account-numbers.sql";

    [Fact]
    public void Migration_follows_the_mask_limits() =>
        AssertFollowsLimits(new AddAssetTypeDetailsAndProtectedValues().UpOperations.OfType<SqlOperation>().Single().Sql);

    [Fact]
    public void Catch_up_script_follows_the_mask_limits() =>
        AssertFollowsLimits(ReadScript(SCRIPT));

    [Fact]
    public void Count_script_trims_the_same_characters() => AssertTrimsLikeTheApplication(ReadScript(COUNT_SCRIPT));

    private static string ReadScript(string path) => File.ReadAllText(Path.Join(Path.GetDirectoryName(ThisFile()), path));

    private static void AssertFollowsLimits(string sql)
    {
        sql.Should().Contain($"LEN([number].[Trimmed]) >= {SensitiveValueMask.MinimumLengthToShow}")
            .And.Contain($"RIGHT([number].[Trimmed], {SensitiveValueMask.DefaultVisibleCharacters})")
            .And.Contain("SELECT TRIM(@whiteSpace FROM [AccountNumber]")
            .And.NotContain("LTRIM(").And.NotContain("RTRIM(");
        AssertTrimsLikeTheApplication(sql);
    }

    private static void AssertTrimsLikeTheApplication(string sql) =>
        Regex.Matches(sql, @"NCHAR\((\d+)\)").Select(match => (char)int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .Should().BeEquivalentTo(
                Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(code => (char)code).Where(char.IsWhiteSpace),
                "string.Trim() removes these characters");

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
