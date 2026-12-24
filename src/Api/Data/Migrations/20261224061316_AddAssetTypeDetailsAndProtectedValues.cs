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
        // The characters that .NET's string.Trim() removes. LTRIM, RTRIM and TRIM() without a list remove
        // spaces only.
        private const string DECLARE_WHITE_SPACE = """
            DECLARE @whiteSpace nvarchar(25) = CONCAT(
                NCHAR(9), NCHAR(10), NCHAR(11), NCHAR(12), NCHAR(13), NCHAR(32), NCHAR(133), NCHAR(160), NCHAR(5760),
                NCHAR(8192), NCHAR(8193), NCHAR(8194), NCHAR(8195), NCHAR(8196), NCHAR(8197), NCHAR(8198), NCHAR(8199),
                NCHAR(8200), NCHAR(8201), NCHAR(8202), NCHAR(8232), NCHAR(8233), NCHAR(8239), NCHAR(8287), NCHAR(12288));
            """;

        // ProtectedValues must be readable by SensitiveValueSet, and the suffix must follow
        // SensitiveValueMask: the last 4 characters, or an empty text for a value of fewer than 8,
        // both without surrounding white space. A number of white space only is not copied.
        private const string COPY_ACCOUNT_NUMBERS = $$"""
            {{DECLARE_WHITE_SPACE}}

            UPDATE [asset]
            SET [ProtectedValues] = CONCAT(N'{"accountNumber":"', STRING_ESCAPE([AccountNumber], 'json'), N'"}'),
                [ProtectedValueSuffixes] = CONCAT(
                    N'{"accountNumber":"',
                    CASE WHEN LEN([number].[Trimmed]) >= 8
                         THEN STRING_ESCAPE(RIGHT([number].[Trimmed], 4), 'json')
                         ELSE N'' END,
                    N'"}')
            FROM [Assets] AS [asset]
            CROSS APPLY (SELECT TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2) AS [Trimmed]) AS [number]
            WHERE LEN([number].[Trimmed]) > 0;

            IF EXISTS (
                SELECT 1 FROM [Assets]
                WHERE LEN(TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2)) > 0
                  AND ([ProtectedValues] IS NULL
                       OR ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') COLLATE Latin1_General_BIN2
                          <> [AccountNumber] COLLATE Latin1_General_BIN2))
                THROW 50000, 'An account number was not copied exactly. The migration was stopped.', 1;
            """;

        private const string RESTORE_ACCOUNT_NUMBERS = $$"""
            {{DECLARE_WHITE_SPACE}}

            UPDATE [Assets]
            SET [AccountNumber] = JSON_VALUE([ProtectedValues], '$.accountNumber')
            WHERE JSON_VALUE([ProtectedValues], '$.accountNumber') IS NOT NULL
              AND LEN(TRIM(@whiteSpace FROM ISNULL([AccountNumber], N'') COLLATE Latin1_General_BIN2)) = 0;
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
