-- Counts the account numbers that copy-late-asset-account-numbers.sql would copy. It changes nothing.
--
-- When: before that script. See "Release steps for AddAssetTypeDetailsAndProtectedValues" in
-- docs/features/05-assets-portfolio.md.
-- How:  Invoke-Sqlcmd -InputFile scripts/sql/count-late-asset-account-numbers.sql -AbortOnError -ErrorAction Stop ...
--
-- The condition must stay the same as in that script. It never prints an account number.

SET NOCOUNT ON;

-- The characters that .NET's string.Trim() removes. LTRIM, RTRIM and TRIM() without a list remove spaces only.
DECLARE @whiteSpace nvarchar(25) = CONCAT(
    NCHAR(9), NCHAR(10), NCHAR(11), NCHAR(12), NCHAR(13), NCHAR(32), NCHAR(133), NCHAR(160), NCHAR(5760),
    NCHAR(8192), NCHAR(8193), NCHAR(8194), NCHAR(8195), NCHAR(8196), NCHAR(8197), NCHAR(8198), NCHAR(8199),
    NCHAR(8200), NCHAR(8201), NCHAR(8202), NCHAR(8232), NCHAR(8233), NCHAR(8239), NCHAR(8287), NCHAR(12288));

SELECT COUNT(*) AS [RowsFound] FROM [Assets]
WHERE LEN(TRIM(@whiteSpace FROM [AccountNumber] COLLATE Latin1_General_BIN2)) > 0
  AND ([ProtectedValues] IS NULL
       OR ISNULL(JSON_VALUE([ProtectedValues], '$.accountNumber'), N'') + N'|' COLLATE Latin1_General_BIN2
          <> [AccountNumber] + N'|' COLLATE Latin1_General_BIN2);
