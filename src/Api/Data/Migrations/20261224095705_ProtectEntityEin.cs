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
    ///         and rolls back when a copy differs, when an EIN is not a text, when one row holds two
    ///         different EINs, or when an EIN is still in the JSON after the removal, as with a key that
    ///         is stored twice. An empty EIN is removed without a copy.
    ///     </para>
    ///     <para>
    ///         Down writes each EIN back into the metadata of its entity type. It never chooses between
    ///         two numbers and never drops one: it fails and rolls back, before it changes anything,
    ///         while the metadata holds an EIN that differs from the protected one, or while an entity
    ///         without business or trust metadata holds an EIN. The metadata value is usually the newer
    ///         one, but not when an earlier API version saved at the same moment as this one, and the
    ///         value that Down does not restore is lost with the column. An EIN that is only in the
    ///         metadata stays there.
    ///     </para>
    ///     <para>
    ///         "Reverting ProtectEntityEin" in docs/features/12-entity-structure.md says how to find and
    ///         resolve the rows that stop Down.
    ///     </para>
    /// </remarks>
    public partial class ProtectEntityEin : Migration
    {
        // The characters that .NET's string.Trim() removes. TRIM() without a list removes spaces only.
        private const string DECLARE_WHITE_SPACE = """
            DECLARE @whiteSpace nvarchar(25) = CONCAT(
                NCHAR(9), NCHAR(10), NCHAR(11), NCHAR(12), NCHAR(13), NCHAR(32), NCHAR(133), NCHAR(160), NCHAR(5760),
                NCHAR(8192), NCHAR(8193), NCHAR(8194), NCHAR(8195), NCHAR(8196), NCHAR(8197), NCHAR(8198), NCHAR(8199),
                NCHAR(8200), NCHAR(8201), NCHAR(8202), NCHAR(8232), NCHAR(8233), NCHAR(8239), NCHAR(8287), NCHAR(12288));
            """;

        // ProtectedValues must be readable by SensitiveValueSet, and the suffix must follow
        // SensitiveValueMask: the last 4 characters, or an empty text for a value of fewer than 8, both
        // without surrounding white space.
        // OPENJSON reads texts of any length; comparing as varbinary also counts trailing spaces.
        private const string MOVE_EINS = $$"""
            SET XACT_ABORT ON;
            {{DECLARE_WHITE_SPACE}}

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
                 WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein'
                   AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0),
                (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Trust]) AS [j]
                 WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein'
                   AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0)
            FROM [Entities] AS [e];

            IF EXISTS (
                SELECT 1 FROM @source
                WHERE [BusinessEin] IS NOT NULL AND [TrustEin] IS NOT NULL
                  AND CONVERT(varbinary(max), [BusinessEin]) <> CONVERT(varbinary(max), [TrustEin]))
                THROW 50000, 'An entity holds two different EINs. The migration was stopped.', 1;

            UPDATE [e]
            SET [ProtectedValues] = CONCAT(N'{"ein":"', STRING_ESCAPE([v].[Ein], 'json'), N'"}'),
                [ProtectedValueSuffixes] = CONCAT(
                    N'{"ein":"',
                    CASE WHEN LEN([t].[Trimmed]) >= 8 THEN STRING_ESCAPE(RIGHT([t].[Trimmed], 4), 'json') ELSE N'' END,
                    N'"}')
            FROM [Entities] AS [e]
            INNER JOIN @source AS [s] ON [s].[Id] = [e].[Id]
            CROSS APPLY (SELECT COALESCE([s].[BusinessEin], [s].[TrustEin]) AS [Ein]) AS [v]
            CROSS APPLY (SELECT TRIM(@whiteSpace FROM [v].[Ein] COLLATE Latin1_General_BIN2) AS [Trimmed]) AS [t]
            WHERE [v].[Ein] IS NOT NULL;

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

            IF EXISTS (
                SELECT 1 FROM [Entities] AS [e]
                CROSS APPLY (SELECT [key], [value] FROM OPENJSON([e].[Business])
                             UNION ALL SELECT [key], [value] FROM OPENJSON([e].[Trust])) AS [j]
                WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein'
                  AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0)
                THROW 50000, 'An EIN is still in the metadata after the removal, for example because the key is stored twice. The migration was stopped.', 1;
            """;

        // The count reads the table, so its lock is taken for certain and is held until the transaction
        // of the migration ends. No write can then come between the checks, the restore and the drop.
        private const string RESTORE_EINS = $$"""
            SET XACT_ABORT ON;
            {{DECLARE_WHITE_SPACE}}
            DECLARE @locked int = (SELECT COUNT(*) FROM [Entities] WITH (TABLOCKX, HOLDLOCK));

            IF EXISTS (
                SELECT 1 FROM [Entities] AS [e]
                CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [p]
                CROSS APPLY (SELECT [key], [value] FROM OPENJSON([e].[Business])
                             UNION ALL SELECT [key], [value] FROM OPENJSON([e].[Trust])) AS [j]
                WHERE [p].[key] = N'ein' AND [p].[value] IS NOT NULL
                  AND [j].[key] COLLATE Latin1_General_BIN2 = N'Ein'
                  AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0
                  AND CONVERT(varbinary(max), [j].[value]) <> CONVERT(varbinary(max), [p].[value]))
                THROW 50000, 'The metadata of an entity holds an EIN that differs from the protected one. Nothing was changed. Resolve these entities first: see "Reverting ProtectEntityEin" in docs/features/12-entity-structure.md.', 1;

            IF EXISTS (
                SELECT 1 FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
                WHERE [j].[key] = N'ein' AND [j].[value] IS NOT NULL
                  AND NOT (([e].[Type] = N'Business' AND [e].[Business] IS NOT NULL)
                        OR ([e].[Type] = N'Trust' AND [e].[Trust] IS NOT NULL)))
                THROW 50000, 'An entity holds an EIN and has no metadata to restore it into. Nothing was changed. Save metadata for these entities first: see "Reverting ProtectEntityEin" in docs/features/12-entity-structure.md.', 1;

            UPDATE [e] SET [Business] = JSON_MODIFY([e].[Business], '$.Ein', [j].[value])
            FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
            WHERE [j].[key] = N'ein' AND [j].[value] IS NOT NULL AND [e].[Type] = N'Business';

            UPDATE [e] SET [Trust] = JSON_MODIFY([e].[Trust], '$.Ein', [j].[value])
            FROM [Entities] AS [e] CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
            WHERE [j].[key] = N'ein' AND [j].[value] IS NOT NULL AND [e].[Type] = N'Trust';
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
