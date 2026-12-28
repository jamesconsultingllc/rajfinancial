using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RajFinancial.Api.Data.Migrations;
using RajFinancial.Api.Services.AssetService.Sensitive;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>
///     The migration and the catch-up script compute the visible part of an EIN in SQL. It must follow
///     the same limits as <see cref="SensitiveValueMask"/>.
/// </summary>
public partial class EntityEinCopySqlTests
{
    private const string SCRIPT = "../../../../scripts/sql/copy-late-entity-eins.sql";

    [Fact]
    public void Migration_follows_the_mask_limits() =>
        AssertFollowsLimits(
            new ProtectEntityEin().UpOperations.OfType<SqlOperation>().Single().Sql);

    [Fact]
    public void Catch_up_script_follows_the_mask_limits_and_never_prints_a_value()
    {
        var sql = File.ReadAllText(Path.Join(Path.GetDirectoryName(ThisFile()), SCRIPT));

        AssertFollowsLimits(sql);
        sql.Split('\n').Where(line => line.StartsWith("SELECT", StringComparison.Ordinal) && line.Contains("FROM @late"))
            .Should().HaveCount(2).And.NotContain(line => line.Contains("[Ein]"));
    }

    [Fact]
    public void Down_treats_the_same_characters_as_white_space_as_the_application() =>
        AssertTrimsAsTheApplication(new ProtectEntityEin().DownOperations.OfType<SqlOperation>().Single().Sql);

    private static void AssertFollowsLimits(string sql)
    {
        sql.Should().Contain($"LEN([t].[Trimmed]) >= {SensitiveValueMask.MinimumLengthToShow}")
            .And.Contain($"RIGHT([t].[Trimmed], {SensitiveValueMask.DefaultVisibleCharacters})");
        AssertTrimsAsTheApplication(sql);
    }

    // SensitiveValueMask uses string.Trim(), which removes every white-space character.
    private static void AssertTrimsAsTheApplication(string sql)
    {
        var trimmed = NumberedCharacter().Matches(sql).Select(match => (char)int.Parse(match.Groups[1].Value));
        trimmed.Should().Equal(Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(code => (char)code).Where(char.IsWhiteSpace));
        sql.Should().NotContain("LTRIM").And.NotContain("RTRIM");
    }

    [GeneratedRegex(@"NCHAR\((\d+)\)")]
    private static partial Regex NumberedCharacter();

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
