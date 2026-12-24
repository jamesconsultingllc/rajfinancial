using System.Runtime.CompilerServices;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RajFinancial.Api.Data.Migrations;
using RajFinancial.Api.Services.AssetService.Sensitive;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     The migration and the catch-up script compute the visible part of an account number in SQL. It
///     must follow the same limits as <see cref="SensitiveValueMask"/>.
/// </summary>
public class AccountNumberCopySqlTests
{
    private const string SCRIPT = "../../../../scripts/sql/copy-late-asset-account-numbers.sql";

    [Fact]
    public void Migration_follows_the_mask_limits() =>
        AssertFollowsLimits(new AddAssetTypeDetailsAndProtectedValues().UpOperations.OfType<SqlOperation>().Single().Sql);

    [Fact]
    public void Catch_up_script_follows_the_mask_limits() =>
        AssertFollowsLimits(File.ReadAllText(Path.Join(Path.GetDirectoryName(ThisFile()), SCRIPT)));

    private static void AssertFollowsLimits(string sql) =>
        sql.Should().Contain($"LEN(LTRIM(RTRIM([AccountNumber]))) >= {SensitiveValueMask.MinimumLengthToShow}")
            .And.Contain($"RIGHT(LTRIM(RTRIM([AccountNumber])), {SensitiveValueMask.DefaultVisibleCharacters})");

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
