namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Backing store for confirmation tokens (B2 AC4/5/6).
/// </summary>
/// <remarks>
/// <see cref="InMemory"/> is permitted only in Development hosts; the
/// <c>AiOptionsValidator</c> deploy gate fails non-Dev startup that selects
/// <see cref="InMemory"/>. <see cref="Azure"/> is reserved for PR-C
/// (TableStorage backing) — selecting it in PR-B fails fast with
/// <see cref="System.NotSupportedException"/> at
/// <c>IConfirmationTokenStore</c> resolution time.
/// </remarks>
public enum AiConfirmTokenStorageType
{
    /// <summary>Default — invalid; signals missing configuration.</summary>
    Unknown = 0,

    /// <summary>In-process dictionary. Dev-only; loses tokens across host restarts.</summary>
    InMemory = 1,

    /// <summary>Azure Table Storage. PR-C scope; not implemented in PR-B.</summary>
    Azure = 2,
}
