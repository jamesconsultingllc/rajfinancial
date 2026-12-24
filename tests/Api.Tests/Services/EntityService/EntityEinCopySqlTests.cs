using System.Runtime.CompilerServices;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RajFinancial.Api.Data.Migrations;
using RajFinancial.Api.Services.AssetService.Sensitive;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>
///     The migration and the catch-up script compute the visible part of an EIN in SQL. It must follow
///     the same limits as <see cref="SensitiveValueMask"/>.
/// </summary>
public class EntityEinCopySqlTests
{
    private const string SCRIPT = "../../../../scripts/sql/copy-late-entity-eins.sql";

    [Fact]
    public void Migration_follows_the_mask_limits() =>
        AssertFollowsLimits(
            new ProtectEntityEin().UpOperations.OfType<SqlOperation>().Single().Sql,
            "COALESCE([s].[BusinessEin], [s].[TrustEin])");

    [Fact]
    public void Catch_up_script_follows_the_mask_limits_and_never_prints_a_value()
    {
        var sql = File.ReadAllText(Path.Join(Path.GetDirectoryName(ThisFile()), SCRIPT));

        AssertFollowsLimits(sql, "[late].[Ein]");
        sql.Split('\n').Where(line => line.StartsWith("SELECT", StringComparison.Ordinal) && line.Contains("FROM @late"))
            .Should().HaveCount(2).And.NotContain(line => line.Contains("[Ein]"));
    }

    private static void AssertFollowsLimits(string sql, string value) =>
        sql.Should().Contain($"LEN(LTRIM(RTRIM({value}))) >= {SensitiveValueMask.MinimumLengthToShow}")
            .And.Contain($"LTRIM(RTRIM({value})), {SensitiveValueMask.DefaultVisibleCharacters})");

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
