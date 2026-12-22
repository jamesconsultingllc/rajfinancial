using RajFinancial.Shared.Contracts.Storage;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Services.RateLimit;

/// <summary>Strongly-typed binding for the <c>RateLimit</c> configuration section.</summary>
public sealed class RateLimitOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "RateLimit";

    /// <summary>Master kill-switch. When <c>false</c>, the middleware is a no-op.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Name of the connection string the rate-limit Table Storage client should resolve.
    ///     Defaults to <c>AzureWebJobsStorage</c> for friction-free local dev (Azurite).
    ///     Production MUST point at a separate Storage Account. Used only when
    ///     <see cref="StorageAuthentication" /> is <see cref="TableStorageAuthentication.ConnectionString" />.
    /// </summary>
    public string StorageConnectionName { get; set; } = "AzureWebJobsStorage";

    /// <summary>
    ///     How the rate-limit store authenticates to Table Storage. Default
    ///     <see cref="TableStorageAuthentication.ConnectionString" /> (unchanged behaviour). In
    ///     <see cref="TableStorageAuthentication.SystemAssignedManagedIdentity" /> mode
    ///     <see cref="StorageConnectionName" /> is ignored (never read), not rejected, because it defaults
    ///     to <c>AzureWebJobsStorage</c>; remove an explicit setting once rollback to the connection
    ///     string is no longer needed.
    /// </summary>
    public TableStorageAuthentication StorageAuthentication { get; set; } = TableStorageAuthentication.ConnectionString;

    /// <summary>
    ///     Table service endpoint (<c>https://&lt;account&gt;.table.core.windows.net/</c>, no path,
    ///     query or SAS) used only when <see cref="StorageAuthentication" /> is
    ///     <see cref="TableStorageAuthentication.SystemAssignedManagedIdentity" />. Must be unset otherwise.
    /// </summary>
    public string? StorageTableServiceUri { get; set; }

    /// <summary>Azure Table name. 3-63 alphanumerics per Azure naming rules.</summary>
    public string TableName { get; set; } = "RateLimitCounters";

    /// <summary>Maximum optimistic-concurrency retry attempts on 412 conflicts.</summary>
    public int RetryAttempts { get; set; } = 5;

    /// <summary>Maximum jitter (ms) added to each retry. Full-jitter strategy.</summary>
    public int JitterMaxMs { get; set; } = 50;

    /// <summary>Retention for cleanup of expired counter rows. Defaults to 7 days.</summary>
    public TimeSpan CleanupRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>
    ///     Per-<see cref="SubscriptionTier" /> limits for
    ///     <see cref="RateLimitPolicyKind.AiToolCalling" /> endpoints.
    ///     <see cref="SubscriptionTier.Premium" /> entry is REQUIRED when <see cref="Enabled" /> is <c>true</c>
    ///     and serves as the most-permissive fallback when a caller's tier is missing or unknown.
    /// </summary>
    public IDictionary<SubscriptionTier, AiPolicyOptions> AiTierPolicies { get; set; }
        = new Dictionary<SubscriptionTier, AiPolicyOptions>();
}

/// <summary>Per-policy numeric limits and failure mode.</summary>
public sealed class AiPolicyOptions
{
    public int RequestsPerMinute { get; set; } = 60;
    public int RequestsPerHour { get; set; } = 1000;
    public RateLimitFailureMode FailureMode { get; set; } = RateLimitFailureMode.FailClosed;
}
