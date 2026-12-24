using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RajFinancial.Api.Data.Migrations
{
    /// <summary>
    ///     Adds the metadata, protected-value and visible-suffix columns to Assets and copies each
    ///     existing account number into the new storage.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The AccountNumber column stays in place with its values, so nothing is lost. Up fails and
    ///         rolls back when a copied value differs from its source.
    ///     </para>
    ///     <para>
    ///         Down writes an account number back only where AccountNumber is empty, so a number that an
    ///         earlier API version saved after Up stays. A number that such a version cleared after Up
    ///         comes back, because it looks like one that the new version stored. Metadata, routing
    ///         numbers, EINs and VINs have no earlier column and are removed by Down.
    ///     </para>
    /// </remarks>
    public partial class AddAssetTypeDetailsAndProtectedValues : Migration
    {
        // ProtectedValues must be readable by SensitiveValueSet, and the suffix must follow
        // SensitiveValueMask: the last 4 characters, or an empty text for a value of fewer than 8.
        private const string COPY_ACCOUNT_NUMBERS = """
            UPDATE [Assets]
            SET [ProtectedValues] = CONCAT(N'{"accountNumber":"', STRING_ESCAPE([AccountNumber], 'json'), N'"}'),
                [ProtectedValueSuffixes] = CONCAT(
                    N'{"accountNumber":"',
                    CASE WHEN LEN(LTRIM(RTRIM([AccountNumber]))) >= 8
                         THEN STRING_ESCAPE(RIGHT(LTRIM(RTRIM([AccountNumber])), 4), 'json')
                         ELSE N'' END,
                    N'"}')
            WHERE LEN(LTRIM([AccountNumber])) > 0;

            IF EXISTS (
                SELECT 1 FROM [Assets]
                WHERE LEN(LTRIM([AccountNumber])) > 0
                  AND ([ProtectedValues] IS NULL
                       OR ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') COLLATE Latin1_General_BIN2
                          <> [AccountNumber] COLLATE Latin1_General_BIN2))
                THROW 50000, 'An account number was not copied exactly. The migration was stopped.', 1;
            """;

        private const string RESTORE_ACCOUNT_NUMBERS = """
            UPDATE [Assets]
            SET [AccountNumber] = JSON_VALUE([ProtectedValues], '$.accountNumber')
            WHERE JSON_VALUE([ProtectedValues], '$.accountNumber') IS NOT NULL
              AND LEN(LTRIM(ISNULL([AccountNumber], N''))) = 0;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MetadataJson",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedValueSuffixes",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedValues",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql(AsSeparateBatch(COPY_ACCOUNT_NUMBERS));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AsSeparateBatch(RESTORE_ACCOUNT_NUMBERS));

            migrationBuilder.DropColumn(
                name: "MetadataJson",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ProtectedValueSuffixes",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ProtectedValues",
                table: "Assets");
        }

        // An idempotent script compiles every statement, also for a migration it skips. EXEC delays
        // that until the statement runs, so the script stays valid if a later migration drops a column.
        private static string AsSeparateBatch(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";
    }
}
