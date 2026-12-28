using AwesomeAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RajFinancial.Api.Data.Migrations;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>
///     What the AB#1321 migration does, read from its operations. Running it needs SQL Server.
/// </summary>
public sealed class EntityEinMigrationTests
{
    private static readonly ProtectEntityEin Migration = new();

    [Fact]
    public void Up_only_adds_columns_and_then_moves_the_values()
    {
        var operations = Migration.UpOperations;

        operations.Take(2).Should().AllBeOfType<AddColumnOperation>()
            .And.OnlyContain(o => ((AddColumnOperation)o).Table == "Entities" && ((AddColumnOperation)o).IsNullable);
        operations.Should().HaveCount(3).And.NotContain(o => o is DropColumnOperation);
        operations[2].Should().BeOfType<SqlOperation>();
    }

    [Fact]
    public void Up_checks_every_copy_before_it_removes_the_original()
    {
        var sql = ((SqlOperation)Migration.UpOperations[2]).Sql;

        var copy = sql.IndexOf("SET [ProtectedValues]", StringComparison.Ordinal);
        var check = sql.IndexOf("not copied exactly", StringComparison.Ordinal);
        var removal = sql.IndexOf("JSON_MODIFY", StringComparison.Ordinal);
        copy.Should().BePositive();
        check.Should().BeGreaterThan(copy);
        removal.Should().BeGreaterThan(check);
        sql.Should().StartWith("EXEC(N'").And.Contain("two different EINs").And.Contain("not stored as a text")
            .And.NotContain("JSON_VALUE", "it cuts off long texts");
    }

    [Fact]
    public void Down_restores_the_values_before_it_drops_the_columns()
    {
        var operations = Migration.DownOperations;

        var sql = operations[0].Should().BeOfType<SqlOperation>().Which.Sql;
        sql.IndexOf("THROW", StringComparison.Ordinal).Should()
            .BePositive().And.BeLessThan(sql.IndexOf("JSON_MODIFY", StringComparison.Ordinal));
        operations.Skip(1).Should().HaveCount(2).And.AllBeOfType<DropColumnOperation>();
    }
}
