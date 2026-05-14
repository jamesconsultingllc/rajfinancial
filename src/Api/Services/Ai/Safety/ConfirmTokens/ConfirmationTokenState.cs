namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Lifecycle state of a confirmation token row in the confirm-token store.
/// </summary>
/// <remarks>
/// <para>
/// State transitions (CAS via ETag — see <c>IConfirmationTokenStore</c>):
/// <list type="bullet">
///   <item><see cref="Issued"/> → <see cref="InFlight"/> on first <c>ClaimAsync</c></item>
///   <item><see cref="InFlight"/> → <see cref="Completed"/> on <c>CompleteAsync</c></item>
///   <item><see cref="InFlight"/> → <see cref="Issued"/> on <c>AbandonAsync</c> (caller failure mid-flight)</item>
/// </list>
/// </para>
/// <para>
/// <b>Stale <see cref="InFlight"/></b> past the configured grace window (default 30s)
/// surfaces to the caller as <c>AI_CONFIRM_EXECUTION_INCOMPLETE</c> — the store
/// MUST NEVER silently re-execute a write whose previous attempt's outcome is
/// unknown (B2 AC5 / AB#658).
/// </para>
/// </remarks>
internal enum ConfirmationTokenState
{
    /// <summary>Default — invalid; signals an uninitialized row.</summary>
    Unknown = 0,

    /// <summary>Token issued by a WritePreview tool; not yet claimed.</summary>
    Issued = 1,

    /// <summary>Currently being executed by the matching Confirm tool. Stale-after-grace → execution-incomplete.</summary>
    InFlight = 2,

    /// <summary>
    /// Confirm tool finished; <c>ResultPayloadJson</c> populated. Subsequent <c>ClaimAsync</c> calls
    /// against this row are idempotent replays that return <c>AlreadyCompleted</c> with the cached payload —
    /// regardless of whether <c>ExpiresAt</c> has elapsed. Once a token is <see cref="Completed"/> it is
    /// terminal: it is never re-issued, never executed again, and store-level eviction MUST NOT remove it
    /// until the operator's retention policy decides to (separate concern from token TTL).
    /// </summary>
    Completed = 3,
}
