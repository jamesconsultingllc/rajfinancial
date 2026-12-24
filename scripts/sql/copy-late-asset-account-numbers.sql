-- Copies account numbers that an earlier API version wrote to Assets.AccountNumber into
-- Assets.ProtectedValues, and prints how many rows it found.
--
-- When: after the new API version is live and no instance of the earlier version is running. Safe to
-- repeat. Assets.AccountNumber may be dropped only when a run finds 0 rows.
-- Stop the earlier version before the migration starts, and run count-late-asset-account-numbers.sql
-- first: see "Release steps for AddAssetTypeDetailsAndProtectedValues" in
-- docs/features/05-assets-portfolio.md.
-- How:  Invoke-Sqlcmd -InputFile scripts/sql/copy-late-asset-account-numbers.sql -AbortOnError -ErrorAction Stop ...
--
-- Why a difference means an earlier version wrote the row: this version never writes a value to
-- AccountNumber, it only empties it when an account number is replaced or cleared.
-- The script reads ProtectedValues as JSON, so it stops when the stored form is no longer JSON.
-- It must run before the values are encrypted. It never prints an account number.

SET XACT_ABORT ON;
SET NOCOUNT ON;

-- The characters that .NET's string.Trim() removes. LTRIM, RTRIM and TRIM() without a list remove spaces only.
DECLARE @whiteSpace nvarchar(25) = CONCAT(
    NCHAR(9), NCHAR(10), NCHAR(11), NCHAR(12), NCHAR(13), NCHAR(32), NCHAR(133), NCHAR(160), NCHAR(5760),
    NCHAR(8192), NCHAR(8193), NCHAR(8194), NCHAR(8195), NCHAR(8196), NCHAR(8197), NCHAR(8198), NCHAR(8199),
    NCHAR(8200), NCHAR(8201), NCHAR(8202), NCHAR(8232), NCHAR(8233), NCHAR(8239), NCHAR(8287), NCHAR(12288));

BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM [Assets] WITH (UPDLOCK, HOLDLOCK)
           WHERE LEN(TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2)) > 0
             AND ISJSON(ISNULL([ProtectedValues], N'{}')) = 0)
    THROW 50001, 'ProtectedValues is not JSON. Nothing was copied.', 1;

DECLARE @late TABLE ([Id] uniqueidentifier PRIMARY KEY);

-- The added character makes trailing spaces count in the comparison.
INSERT INTO @late ([Id])
SELECT [Id] FROM [Assets] WITH (UPDLOCK, HOLDLOCK)
WHERE LEN(TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2)) > 0
  AND ([ProtectedValues] IS NULL
       OR ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') + N'|' COLLATE Latin1_General_BIN2
          <> [AccountNumber] + N'|' COLLATE Latin1_General_BIN2);

-- The visible part must follow SensitiveValueMask, as in the AddAssetTypeDetailsAndProtectedValues migration.
UPDATE [asset]
SET [ProtectedValues] = JSON_MODIFY(ISNULL([ProtectedValues], N'{}'), '$.accountNumber', [AccountNumber]),
    [ProtectedValueSuffixes] = JSON_MODIFY(
        ISNULL([ProtectedValueSuffixes], N'{}'),
        '$.accountNumber',
        CASE WHEN LEN([number].[Trimmed]) >= 8
             THEN RIGHT([number].[Trimmed], 4)
             ELSE N'' END)
FROM [Assets] AS [asset]
INNER JOIN @late AS [late] ON [late].[Id] = [asset].[Id]
CROSS APPLY (SELECT TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2) AS [Trimmed]) AS [number];

IF EXISTS (SELECT 1 FROM [Assets] AS [asset]
           INNER JOIN @late AS [late] ON [late].[Id] = [asset].[Id]
           WHERE ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') + N'|' COLLATE Latin1_General_BIN2
                 <> [AccountNumber] + N'|' COLLATE Latin1_General_BIN2)
    THROW 50002, 'An account number was not copied exactly. Nothing was copied.', 1;

COMMIT TRANSACTION;

SELECT COUNT(*) AS [RowsFound] FROM @late;
