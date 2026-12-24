using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RajFinancial.Api.Data.Migrations
{
    /// <summary>
    ///     Adds the protected-value and visible-suffix columns to Entities and moves each business or
    ///     trust EIN out of its metadata JSON into them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Up removes the EIN from the JSON only after the copy matches it byte for byte. It fails
    ///         and rolls back when a copy differs, when an EIN is not a text, or when one row holds two
    ///         different EINs. An empty EIN is removed without a copy.
    ///     </para>
    ///     <para>
    ///         Down writes each EIN back into the metadata of its entity type and loses nothing else. It
    ///         fails and rolls back, rather than drop an EIN, while an entity without business or trust
    ///         metadata holds one.
    ///     </para>
    /// </remarks>
    public partial class ProtectEntityEin : Migration
    {
        // ProtectedValues must be readable by SensitiveValueSet, and the suffix must follow
        // SensitiveValueMask: the last 4 characters, or an empty text for a value of fewer than 8.
        // It is taken without surrounding spaces, so padding in an older value is not shown as digits.
        // OPENJSON reads texts of any length; comparing as varbinary also counts trailing spaces.
        private const string MOVE_EINS = """
            DECLARE @source TABLE (
                [Id] uniqueidentifier NOT NULL PRIMARY KEY,
                [BusinessEin] nvarchar(max) NULL,
                [TrustEin] nvarchar(max) NULL);

            IF EXISTS (
                    SELECT 1 FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[Business]) AS [j]
                    WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND [j].[type] NOT IN (0, 1))
                OR EXISTS (
                    SELECT 1 FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[Trust]) AS [j]
                    WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND [j].[type] NOT IN (0, 1))
                THROW 50000, 'An EIN is not stored as a text. The migration was stopped.', 1;

            INSERT INTO @source ([Id], [BusinessEin], [TrustEin])
            SELECT [e].[Id],
                (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Business]) AS [j]
                 WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND LEN(LTRIM([j].[value])) > 0),
                (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Trust]) AS [j]
                 WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND LEN(LTRIM([j].[value])) > 0)
            FROM [Entities] AS [e];

            IF EXISTS (
                SELECT 1 FROM @source
                WHERE [BusinessEin] IS NOT NULL AND [TrustEin] IS NOT NULL
                  AND CONVERT(varbinary(max), [BusinessEin]) <> CONVERT(varbinary(max), [TrustEin]))
                THROW 50000, 'An entity holds two different EINs. The migration was stopped.', 1;

            UPDATE [e]
            SET [ProtectedValues] = CONCAT(N'{"ein":"', STRING_ESCAPE(COALESCE([s].[BusinessEin], [s].[TrustEin]), 'json'), N'"}'),
                [ProtectedValueSuffixes] = CONCAT(
                    N'{"ein":"',
                    CASE WHEN LEN(LTRIM(RTRIM(COALESCE([s].[BusinessEin], [s].[TrustEin])))) >= 8
                         THEN STRING_ESCAPE(RIGHT(LTRIM(RTRIM(COALESCE([s].[BusinessEin], [s].[TrustEin]))), 4), 'json')
                         ELSE N'' END,
                    N'"}')
            FROM [Entities] AS [e]
            INNER JOIN @source AS [s] ON [s].[Id] = [e].[Id]
            WHERE COALESCE([s].[BusinessEin], [s].[TrustEin]) IS NOT NULL;

            IF EXISTS (
                SELECT 1 FROM @source AS [s]
                INNER JOIN [Entities] AS [e] ON [e].[Id] = [s].[Id]
                WHERE COALESCE([s].[BusinessEin], [s].[TrustEin]) IS NOT NULL
                  AND ISNULL(CONVERT(varbinary(max), (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[ProtectedValues]) AS [j]
                                                     WHERE [j].[key] = N'ein')), 0x)
                      <> CONVERT(varbinary(max), COALESCE([s].[BusinessEin], [s].[TrustEin])))
                THROW 50000, 'An EIN was not copied exactly. The migration was stopped.', 1;

            UPDATE [Entities] SET [Business] = JSON_MODIFY([Business], '$.Ein', NULL) WHERE [Business] IS NOT NULL;
            UPDATE [Entities] SET [Trust] = JSON_MODIFY([Trust], '$.Ein', NULL) WHERE [Trust] IS NOT NULL;
            """;

        private const string RESTORE_EINS = """
            IF EXISTS (
                SELECT 1 FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
                WHERE [j].[key] = N'ein'
                  AND NOT (([e].[Type] = N'Business' AND [e].[Business] IS NOT NULL)
                        OR ([e].[Type] = N'Trust' AND [e].[Trust] IS NOT NULL)))
                THROW 50000, 'An entity holds an EIN and has no metadata to restore it into. The migration was stopped.', 1;

            UPDATE [e] SET [Business] = JSON_MODIFY([e].[Business], '$.Ein', [j].[value])
            FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
            WHERE [j].[key] = N'ein' AND [e].[Type] = N'Business';

            UPDATE [e] SET [Trust] = JSON_MODIFY([e].[Trust], '$.Ein', [j].[value])
            FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
            WHERE [j].[key] = N'ein' AND [e].[Type] = N'Trust';
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProtectedValueSuffixes",
                table: "Entities",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedValues",
                table: "Entities",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql(AsSeparateBatch(MOVE_EINS));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AsSeparateBatch(RESTORE_EINS));

            migrationBuilder.DropColumn(
                name: "ProtectedValueSuffixes",
                table: "Entities");

            migrationBuilder.DropColumn(
                name: "ProtectedValues",
                table: "Entities");
        }

        // An idempotent script compiles every statement, also for a migration it skips. EXEC delays
        // that until the statement runs, so the script stays valid if a later migration drops a column.
        private static string AsSeparateBatch(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";
    }
}
