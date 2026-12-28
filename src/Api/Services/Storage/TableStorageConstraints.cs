namespace RajFinancial.Api.Services.Storage;

/// <summary>
///     Constraints both Table stores observe, stated once: the Azure Table Storage transaction limit and the table-name
///     rule for each <see cref="TableProvisioning" /> policy (AB#674 B1).
/// </summary>
/// <remarks>
///     One class rather than one per concern: every type <c>TableStorageRateLimitStore</c> depends on counts towards the
///     Sonar S1200 limit of 30 dependent types (an error in this repository), and that store is at the limit.
/// </remarks>
internal static class TableStorageConstraints
{
    /// <summary>The most operations one entity-group transaction (batch) may contain.</summary>
    internal const int MaxTransactionActions = 100;

    /// <summary>A store that may create its table was given a table name; it reads the name at first use.</summary>
    internal const string ConnectionStringTableNameGiven =
        "A connection-string store reads its table name at first use, so it is given none.";

    /// <summary>A store that must find its table already present was given no table name.</summary>
    internal const string KeylessTableNameMissing =
        "A keyless store needs the table name read with its client.";
}
