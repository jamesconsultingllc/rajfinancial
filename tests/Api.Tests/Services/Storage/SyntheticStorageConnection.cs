namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Synthetic legacy connection strings for keyless-path tests (no real account or key).</summary>
internal static class SyntheticStorageConnection
{
    /// <summary>The account named by <see cref="LoopbackOnly"/>.</summary>
    public const string LoopbackOnlyAccount = "examplelegacy01";

    /// <summary>
    /// A parseable shared-key connection string with a synthetic key, whose table endpoint is a closed loopback
    /// port, so a fallback regression that used it would target this machine, not a real account or a running
    /// Azurite instance. The runner's HTTP proxy settings are not controlled.
    /// </summary>
    public const string LoopbackOnly =
        "DefaultEndpointsProtocol=http;AccountName=" + LoopbackOnlyAccount + ";AccountKey=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=;" +
        "TableEndpoint=http://127.0.0.1:9/" + LoopbackOnlyAccount;

    /// <summary>The local emulator (Azurite) connection string, as configured for local development.</summary>
    public const string DevelopmentStorage = "UseDevelopmentStorage=true";

    /// <summary>The account name of <see cref="DevelopmentStorage"/>.</summary>
    public const string DevelopmentStorageAccount = "devstoreaccount1";

    /// <summary>
    /// The connection name the deployed Function App's settings give both stores. Tests map it only to in-memory
    /// loopback or emulator values, so a regression that falls back to it never reaches a real account.
    /// </summary>
    public const string DeployedConnectionName = "AzureStorageConnection";

    /// <summary>A test-specific legacy connection name, never one a real environment defines.</summary>
    public const string ExampleLegacyName = "ExampleLegacy";

    /// <summary>
    /// The rate-limit store's default connection name, pinned as a literal so that a changed production
    /// default fails the tests that rely on it.
    /// </summary>
    public const string RateLimitDefaultConnectionName = "AzureWebJobsStorage";

    private const int ACCOUNT_KEY_BYTES = 32;

    /// <summary>A parseable public-cloud shared-key connection string for a fictitious account, with an all-zero key.</summary>
    public static string PublicCloud(string account) =>
        $"DefaultEndpointsProtocol=https;AccountName={account};AccountKey={Convert.ToBase64String(new byte[ACCOUNT_KEY_BYTES])};EndpointSuffix=core.windows.net";

    /// <summary>A connection or environment-variable name no other test or process uses.</summary>
    public static string UniqueName(string prefix) => prefix + Guid.NewGuid().ToString("N");

    /// <summary>
    /// <paramref name="testNames"/> plus the names a legacy-path regression could otherwise find in the
    /// process environment: <see cref="DeployedConnectionName"/> and <see cref="RateLimitDefaultConnectionName"/>.
    /// </summary>
    public static string[] ShadowedNames(params string[] testNames) =>
        [.. testNames, DeployedConnectionName, RateLimitDefaultConnectionName];

    /// <summary>
    /// Maps every <see cref="ShadowedNames"/> entry to <see cref="LoopbackOnly"/> under both keys a legacy
    /// lookup reads (<c>ConnectionStrings:{name}</c>, then <c>{name}</c>). Both legacy factories consult
    /// configuration before the process environment, so a regression onto the legacy path under any of
    /// these names stays on loopback instead of finding a real connection.
    /// </summary>
    public static Dictionary<string, string?> WithLoopbackShadows(Dictionary<string, string?> settings, params string[] testNames)
    {
        foreach (var name in ShadowedNames(testNames))
        {
            settings[StorageConfigurationKeys.ConnectionString(name)] = LoopbackOnly;
            settings[name] = LoopbackOnly;
        }

        return settings;
    }
}
