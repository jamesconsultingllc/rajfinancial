-- Moves EINs that an earlier API version wrote into Entities.Business or Entities.Trust to
-- Entities.ProtectedValues, and prints what it found.
--
-- When: after the new API version is live and no instance of the earlier version is running. Safe to
-- repeat.
-- How:  Invoke-Sqlcmd -InputFile scripts/sql/copy-late-entity-eins.sql -AbortOnError -ErrorAction Stop ...
--
-- Why an EIN in the metadata means an earlier version wrote the row: the ProtectEntityEin migration
-- removes every EIN from it, and this version never writes one there.
-- A row is copied only while it has no protected EIN, so a newer value is never overwritten. A row
-- whose two values differ is listed by ID for a person to decide, and is left as it is.
-- The script reads ProtectedValues as JSON, so it stops when the stored form is no longer JSON.
-- It must run before the values are encrypted. It never prints an EIN.

SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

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
               AND LEN(LTRIM([j].[value])) > 0) AS [b]
OUTER APPLY (SELECT TOP (1) [j].[value] FROM OPENJSON([e].[Trust]) AS [j]
             WHERE [j].[key] COLLATE Latin1_General_BIN2 = N'Ein' AND [j].[type] = 1
               AND LEN(LTRIM([j].[value])) > 0) AS [t]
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
        CASE WHEN LEN(LTRIM(RTRIM([late].[Ein]))) >= 8
             THEN RIGHT(LTRIM(RTRIM([late].[Ein])), 4)
             ELSE N'' END)
FROM [Entities] AS [e]
INNER JOIN @late AS [late] ON [late].[Id] = [e].[Id]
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

COMMIT TRANSACTION;

SELECT COUNT(*) AS [RowsFound], ISNULL(SUM(CONVERT(int, [Conflicting])), 0) AS [RowsToReview] FROM @late;
SELECT [Id] AS [EntityToReview] FROM @late WHERE [Conflicting] = 1;
