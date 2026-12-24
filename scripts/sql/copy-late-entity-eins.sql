-- Moves EINs that an earlier API version wrote into Entities.Business or Entities.Trust to
-- Entities.ProtectedValues, and prints what it found.
--
-- When: after the new API version is live and no instance of the earlier version is running. Safe to
-- repeat.
-- Stop the earlier version before the migration starts: see "Release steps for ProtectEntityEin" in
-- docs/features/12-entity-structure.md.
-- How:  Invoke-Sqlcmd -InputFile scripts/sql/copy-late-entity-eins.sql -AbortOnError -ErrorAction Stop ...
--
-- Why an EIN in the metadata means an earlier version wrote the row: the ProtectEntityEin migration
-- removes every EIN from it, and this version never adds one there. It empties the metadata value when
-- an EIN is replaced or cleared, so a cleared EIN is not copied back.
-- A row is copied only while it has no protected EIN, so a protected value is never overwritten. A row
-- whose two values differ is listed by ID for a person to decide, and is left as it is. "Entities that
-- the script lists" in docs/features/12-entity-structure.md says how to resolve it.
-- The script reads ProtectedValues as JSON, so it stops when the stored form is no longer JSON.
-- It must run before the values are encrypted. It never prints an EIN.

SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

-- The characters that .NET's string.Trim() removes. TRIM() without a list removes spaces only.
DECLARE @whiteSpace nvarchar(25) = CONCAT(
    NCHAR(9), NCHAR(10), NCHAR(11), NCHAR(12), NCHAR(13), NCHAR(32), NCHAR(133), NCHAR(160), NCHAR(5760),
    NCHAR(8192), NCHAR(8193), NCHAR(8194), NCHAR(8195), NCHAR(8196), NCHAR(8197), NCHAR(8198), NCHAR(8199),
    NCHAR(8200), NCHAR(8201), NCHAR(8202), NCHAR(8232), NCHAR(8233), NCHAR(8239), NCHAR(8287), NCHAR(12288));

DECLARE @late TABLE (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [Ein] nvarchar(max) NULL,
    [Conflicting] bit NOT NULL);

INSERT INTO @late ([Id], [Ein], [Conflicting])
SELECT [e].[Id], COALESCE([b].[value], [t].[value]),
    CASE WHEN CONVERT(varbinary(max), [b].[value]) <> CONVERT(varbinary(max), [t].[value]) THEN 1 ELSE 0 END
FROM [Entities] AS [e] WITH (UPDLOCK, HOLDLOCK)
OUTER APPLY (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Business]) AS [j]
             WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND [j].[type] = 1
               AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0) AS [b]
OUTER APPLY (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Trust]) AS [j]
             WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND [j].[type] = 1
               AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0) AS [t]
WHERE COALESCE([b].[value], [t].[value]) IS NOT NULL;

IF EXISTS (SELECT 1 FROM [Entities] AS [e] INNER JOIN @late AS [late] ON [late].[Id] = [e].[Id]
           WHERE ISJSON(ISNULL([e].[ProtectedValues], N'{}')) = 0)
    THROW 50001, 'ProtectedValues is not JSON. Nothing was copied.', 1;

-- A row that already has a different protected EIN is left for a person.
UPDATE [late] SET [Conflicting] = 1
FROM @late AS [late]
INNER JOIN [Entities] AS [e] ON [e].[Id] = [late].[Id]
CROSS APPLY OPENJSON([e].[ProtectedValues]) AS [j]
WHERE [j].[key] = N'ein' AND CONVERT(varbinary(max), [j].[value]) <> CONVERT(varbinary(max), [late].[Ein]);

-- The visible part must follow SensitiveValueMask, as in the ProtectEntityEin migration.
UPDATE [e]
SET [ProtectedValues] = JSON_MODIFY(ISNULL([e].[ProtectedValues], N'{}'), '$.ein', [late].[Ein]),
    [ProtectedValueSuffixes] = JSON_MODIFY(
        ISNULL([e].[ProtectedValueSuffixes], N'{}'),
        '$.ein',
        CASE WHEN LEN([t].[Trimmed]) >= 8 THEN RIGHT([t].[Trimmed], 4) ELSE N'' END)
FROM [Entities] AS [e]
INNER JOIN @late AS [late] ON [late].[Id] = [e].[Id]
CROSS APPLY (SELECT TRIM(@whiteSpace FROM [late].[Ein] COLLATE Latin1_General_BIN2) AS [Trimmed]) AS [t]
WHERE [late].[Conflicting] = 0;

IF EXISTS (SELECT 1 FROM @late AS [late]
           INNER JOIN [Entities] AS [e] ON [e].[Id] = [late].[Id]
           WHERE [late].[Conflicting] = 0
             AND ISNULL(CONVERT(varbinary(max), (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[ProtectedValues]) AS [j]
                                                WHERE [j].[key] = N'ein')), 0x)
                 <> CONVERT(varbinary(max), [late].[Ein]))
    THROW 50002, 'An EIN was not copied exactly. Nothing was copied.', 1;

UPDATE [e]
SET [Business] = JSON_MODIFY([e].[Business], '$.Ein', NULL),
    [Trust] = JSON_MODIFY([e].[Trust], '$.Ein', NULL)
FROM [Entities] AS [e]
INNER JOIN @late AS [late] ON [late].[Id] = [e].[Id]
WHERE [late].[Conflicting] = 0;

-- Only the rows left for a person may still hold an EIN in the metadata.
IF EXISTS (SELECT 1 FROM [Entities] AS [e]
           CROSS APPLY (SELECT [key], [value] FROM OPENJSON([e].[Business])
                        UNION ALL SELECT [key], [value] FROM OPENJSON([e].[Trust])) AS [j]
           WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein'
             AND LEN(TRIM(@whiteSpace FROM [j].[value] COLLATE Latin1_General_BIN2)) > 0
             AND NOT EXISTS (SELECT 1 FROM @late AS [late] WHERE [late].[Id] = [e].[Id] AND [late].[Conflicting] = 1))
    THROW 50003, 'An EIN is still in the metadata after the removal, for example because the key is stored twice. Nothing was copied.', 1;

COMMIT TRANSACTION;

SELECT COUNT(*) AS [RowsFound], ISNULL(SUM(CONVERT(int, [Conflicting])), 0) AS [RowsToReview] FROM @late;
SELECT [Id] AS [EntityToReview] FROM @late WHERE [Conflicting] = 1;
