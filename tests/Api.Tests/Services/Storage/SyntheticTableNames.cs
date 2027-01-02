namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Fictitious table names for the configuration tests (AB#674): the name a store is first configured with, the
/// different name a later reload sets, names the Azure table naming rules reject (a malformed name, a valid name
/// followed by a line feed, and the reserved name in two letter cases), and a valid name registered as an unrelated
/// DI service.
/// </summary>
internal static class SyntheticTableNames
{
    public const string Initial = "ExampleTableA01";
    public const string Reloaded = "ExampleTableB01";
    public const string Malformed = "1NotATableName";

    // A valid name followed by a line feed, which a $-anchored check accepts.
    public const string EndingInLineFeed = Initial + "\n";

    // Azure reserves the table name "tables"; table names are case-insensitive.
    public const string Reserved = "Tables";
    public const string ReservedOtherCase = "tABLES";

    // A valid table name registered as a string service in DI, which a store's omitted table name would resolve to.
    public const string RegisteredStringService = "ExampleTableC01";
}
