-- Copies account numbers that an earlier API version wrote to Assets.AccountNumber into
-- Assets.ProtectedValues, and prints how many rows it found.
--
-- When: after the new API version is live and no instance of the earlier version is running. Safe to
-- repeat. Assets.AccountNumber may be dropped only when a run finds 0 rows.
-- How:  Invoke-Sqlcmd -InputFile scripts/sql/copy-late-asset-account-numbers.sql -AbortOnError -ErrorAction Stop ...
--
-- Why a difference means an earlier version wrote the row: this version never writes a value to
-- AccountNumber, it only empties it when an account number is replaced or cleared.
-- The script reads ProtectedValues as JSON, so it stops when the stored form is no longer JSON.
-- It must run before the values are encrypted. It never prints an account number.

SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM [Assets] WITH (UPDLOCK, HOLDLOCK)
           WHERE LEN(LTRIM([AccountNumber])) > 0 AND ISJSON(ISNULL([ProtectedValues], N'{}')) = 0)
    THROW 50001, 'ProtectedValues is not JSON. Nothing was copied.', 1;

DECLARE @late TABLE ([Id] uniqueidentifier PRIMARY KEY);

-- The added character makes trailing spaces count in the comparison.
INSERT INTO @late ([Id])
SELECT [Id] FROM [Assets] WITH (UPDLOCK, HOLDLOCK)
WHERE LEN(LTRIM([AccountNumber])) > 0
  AND ([ProtectedValues] IS NULL
       OR ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') + N'|' COLLATE Latin1_General_BIN2
          <> [AccountNumber] + N'|' COLLATE Latin1_General_BIN2);

-- The visible part must follow SensitiveValueMask, as in the AddAssetTypeDetailsAndProtectedValues migration.
UPDATE [asset]
SET [ProtectedValues] = JSON_MODIFY(ISNULL([ProtectedValues], N'{}'), '$.accountNumber', [AccountNumber]),
    [ProtectedValueSuffixes] = JSON_MODIFY(
        ISNULL([ProtectedValueSuffixes], N'{}'),
        '$.accountNumber',
        CASE WHEN LEN(LTRIM(RTRIM([AccountNumber]))) >= 8
             THEN RIGHT(LTRIM(RTRIM([AccountNumber])), 4)
             ELSE N'' END)
FROM [Assets] AS [asset]
INNER JOIN @late AS [late] ON [late].[Id] = [asset].[Id];

IF EXISTS (SELECT 1 FROM [Assets] AS [asset]
           INNER JOIN @late AS [late] ON [late].[Id] = [asset].[Id]
           WHERE ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') + N'|' COLLATE Latin1_General_BIN2
                 <> [AccountNumber] + N'|' COLLATE Latin1_General_BIN2)
    THROW 50002, 'An account number was not copied exactly. Nothing was copied.', 1;

COMMIT TRANSACTION;

SELECT COUNT(*) AS [RowsFound] FROM @late;
