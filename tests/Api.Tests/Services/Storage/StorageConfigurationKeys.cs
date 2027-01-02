namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Configuration keys that the Table Storage tests, and the AI startup and MCP host tests that build the real
/// stores, set or expect in failure messages. They are literals on purpose, independent of the production key
/// constants and options property names, so renaming a setting fails these tests instead of silently
/// orphaning configured values.
/// </summary>
internal static class StorageConfigurationKeys
{
    public const string RateLimitEnabled = "RateLimit:Enabled";
    public const string RateLimitAuthentication = "RateLimit:StorageAuthentication";
    public const string RateLimitTableServiceUri = "RateLimit:StorageTableServiceUri";
    public const string RateLimitConnectionName = "RateLimit:StorageConnectionName";
    public const string RateLimitTableName = "RateLimit:TableName";
    public const string RateLimitRetryAttempts = "RateLimit:RetryAttempts";
    public const string RateLimitJitterMaxMs = "RateLimit:JitterMaxMs";
    public const string RateLimitPremiumRequestsPerMinute = "RateLimit:AiTierPolicies:Premium:RequestsPerMinute";
    public const string RateLimitPremiumRequestsPerHour = "RateLimit:AiTierPolicies:Premium:RequestsPerHour";
    public const string RateLimitPremiumFailureMode = "RateLimit:AiTierPolicies:Premium:FailureMode";

    public const string ConfirmAuthentication = "Ai:Safety:Confirm:Storage:Authentication";
    public const string ConfirmTableServiceUri = "Ai:Safety:Confirm:Storage:TableServiceUri";
    public const string ConfirmConnectionStringName = "Ai:Safety:Confirm:Storage:ConnectionStringName";
    public const string ConfirmStorageType = "Ai:Safety:Confirm:Storage:Type";
    public const string ConfirmTableName = "Ai:Safety:Confirm:Storage:TableName";

    /// <summary>Child-key suffixes that turn a single-value setting into a section.</summary>
    public const string ModeChildSuffix = ":Mode";
    public const string ValueChildSuffix = ":Value";

    private const string CONNECTION_STRINGS_SECTION = "ConnectionStrings:";

    /// <summary>The key that <c>IConfiguration.GetConnectionString(name)</c> reads.</summary>
    public static string ConnectionString(string name) => CONNECTION_STRINGS_SECTION + name;
}
