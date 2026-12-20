using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Configuration for the confirmation-token store backing the preview/confirm
/// protocol (B2 AC4/5/6 — AB#657 #658 #659). Bound under <c>Ai:Safety:Confirm</c>.
/// </summary>
public sealed class AiConfirmOptions
{
    /// <summary>Configuration sub-section under <c>AiSafetyOptions</c>.</summary>
    public const string SectionName = "Confirm";

    /// <summary>
    /// Backing store. <see cref="AiConfirmTokenStorageType.InMemory"/> is allowed
    /// only in the Development host environment; <see cref="AiConfirmTokenStorageType.Azure"/>
    /// lands in PR-C. Default <see cref="AiConfirmTokenStorageType.Unknown"/> so
    /// a host that forgets to set this fails the deploy gate at startup rather
    /// than silently picking an in-memory store.
    /// </summary>
    public AiConfirmStorageOptions Storage { get; set; } = new();

    /// <summary>
    /// Grace window after a token enters InFlight before a stale-claim
    /// surfaces as <c>AI_CONFIRM_EXECUTION_INCOMPLETE</c>. Default 30s.
    /// </summary>
    public TimeSpan InFlightGrace { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Retention window the cleanup sweep applies when reaping expired tokens
    /// from the durable backend. Rows whose <c>ExpiresAt</c> is older than
    /// <c>now - CleanupRetention</c> are deleted. Default 7 days. Validated
    /// <c>&gt; 0</c> by <c>AiOptionsValidator</c>.
    /// </summary>
    /// <remarks>
    /// Azure Table Storage has no native TTL, so this drives the
    /// <c>ConfirmTokenCleanupFunction</c> timer-trigger sweep. The retention
    /// is intentionally longer than <c>ConfirmTokenTtl</c> so the idempotent-
    /// replay window for completed tokens (which keeps the cached result for
    /// post-TTL replays) is preserved across the cleanup boundary.
    /// </remarks>
    public TimeSpan CleanupRetention { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>
/// Storage-backend-specific settings under <c>Ai:Safety:Confirm:Storage</c>.
/// </summary>
public sealed class AiConfirmStorageOptions
{
    /// <summary>Backing store implementation.</summary>
    public AiConfirmTokenStorageType Type { get; set; } = AiConfirmTokenStorageType.Unknown;

    /// <summary>
    /// Name of the connection string to use when <see cref="Type"/> is
    /// <see cref="AiConfirmTokenStorageType.Azure"/> and <see cref="Authentication"/> is
    /// <see cref="TableStorageAuthentication.ConnectionString"/>. Resolved against the
    /// host's configuration; the actual connection string is never stored
    /// here. Ignored for <see cref="AiConfirmTokenStorageType.InMemory"/>; must be unset
    /// when <see cref="Authentication"/> is
    /// <see cref="TableStorageAuthentication.SystemAssignedManagedIdentity"/>.
    /// </summary>
    public string? ConnectionStringName { get; set; }

    /// <summary>
    /// How the Azure backend authenticates. Default
    /// <see cref="TableStorageAuthentication.ConnectionString"/> (unchanged behaviour).
    /// Used only by <see cref="AiConfirmTokenStorageType.Azure"/>, but validated at startup for
    /// every backend, so a malformed, keyless or half-applied setting is never silently ignored.
    /// </summary>
    public TableStorageAuthentication Authentication { get; set; } = TableStorageAuthentication.ConnectionString;

    /// <summary>
    /// Table service endpoint (<c>https://&lt;account&gt;.table.core.windows.net/</c>, no
    /// path, query or SAS) used only when <see cref="Authentication"/> is
    /// <see cref="TableStorageAuthentication.SystemAssignedManagedIdentity"/>; it must be unset in
    /// connection-string mode. Used only by <see cref="AiConfirmTokenStorageType.Azure"/>, but
    /// validated with <see cref="Authentication"/> for every backend.
    /// </summary>
    public string? TableServiceUri { get; set; }

    /// <summary>
    /// Table name for the Azure backend. Default <c>"AiConfirmTokens"</c>.
    /// Ignored for <see cref="AiConfirmTokenStorageType.InMemory"/>.
    /// </summary>
    public string TableName { get; set; } = "AiConfirmTokens";
}
