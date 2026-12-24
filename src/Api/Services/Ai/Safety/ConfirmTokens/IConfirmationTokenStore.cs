namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Distributed-store abstraction backing the preview/confirm protocol
/// (B2 AC4/5/6 — AB#657 #658 #659).
/// </summary>
/// <remarks>
/// <para>
/// Implementations MUST be safe to call concurrently. The 3-state machine
/// (<see cref="ConfirmationTokenState.Issued"/> →
/// <see cref="ConfirmationTokenState.InFlight"/> →
/// <see cref="ConfirmationTokenState.Completed"/>) MUST be enforced via
/// optimistic concurrency (ETag CAS) with bounded retries.
/// </para>
/// <para>
/// <b>Security contract:</b>
/// <list type="bullet">
///   <item>Raw tokens are NEVER persisted — only SHA256.</item>
///   <item>Caller-subject hash is verified on every claim; mismatch surfaces as <see cref="ConfirmTokenClaimKind.CallerMismatch"/> (NOT a distinct error code at HTTP). Distributed stores partitioned by caller-subject hash MAY surface cross-user replays as <see cref="ConfirmTokenClaimKind.NotFound"/> instead — security guarantee (cross-user replay rejected) is preserved; only the diagnostic kind differs.</item>
///   <item>Stale <see cref="ConfirmationTokenState.InFlight"/> past grace → <see cref="ConfirmTokenClaimKind.ExecutionIncomplete"/>; NEVER silently re-executes.</item>
///   <item>Idempotent replay returns the cached <see cref="ConfirmationTokenEntry.ResultPayloadJson"/> only when (subject hash, payload hash) match exactly.</item>
/// </list>
/// </para>
/// </remarks>
internal interface IConfirmationTokenStore
{
    /// <summary>
    /// Issues a fresh token for the given (caller, tool, payload) triple and
    /// persists the row in <see cref="ConfirmationTokenState.Issued"/>.
    /// Returns the raw 256-bit base64url token (the ONLY time it ever leaves
    /// the issuance call site). The store retains only its SHA256.
    /// </summary>
    /// <param name="callerSubjectHash">SHA256 of the authenticated principal's subject id.</param>
    /// <param name="toolScope">WritePreview tool's scope.</param>
    /// <param name="toolName">WritePreview tool's name.</param>
    /// <param name="payloadHashSha256">Hex-encoded SHA256 of the canonicalized preview payload.</param>
    /// <param name="entityId">Optional entity id this preview is bound to (e.g., householdId).</param>
    /// <param name="ttl">Lifetime; <see cref="ConfirmationTokenEntry.ExpiresAt"/> = now + ttl.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The raw token to return to the client. Treat as a bearer secret.</returns>
    Task<string> IssueAsync(
        string callerSubjectHash,
        string toolScope,
        string toolName,
        string payloadHashSha256,
        string? entityId,
        TimeSpan ttl,
        CancellationToken ct);

    /// <summary>
    /// Atomically transitions <c>Issued → InFlight</c>, gates on caller-hash +
    /// payload-hash + TTL, and returns the discriminated outcome. NEVER throws
    /// for expected business outcomes — only for transient storage failures.
    /// </summary>
    /// <remarks>
    /// On <see cref="ConfirmTokenClaimKind.AlreadyCompleted"/>, the
    /// returned entry's <see cref="ConfirmationTokenEntry.ResultPayloadJson"/>
    /// MUST be returned verbatim to the caller (idempotent replay).
    /// </remarks>
    Task<ConfirmTokenClaimResult> ClaimAsync(
        string rawToken,
        string callerSubjectHash,
        string presentedPayloadHashSha256,
        CancellationToken ct);

    /// <summary>
    /// Transitions <c>InFlight → Completed</c>, persisting
    /// <paramref name="resultPayloadJson"/> for future idempotent replays.
    /// MUST validate the row is still in <see cref="ConfirmationTokenState.InFlight"/>
    /// (CAS); if not, throws <see cref="InvalidOperationException"/> — the
    /// caller previously received <see cref="ConfirmTokenClaimKind.Granted"/>
    /// so divergence indicates a programmer error, not a business outcome.
    /// </summary>
    Task CompleteAsync(
        string rawToken,
        string callerSubjectHash,
        string resultPayloadJson,
        CancellationToken ct);

    /// <summary>
    /// Transitions <c>InFlight → Issued</c> when the caller failed mid-flight
    /// before <see cref="CompleteAsync"/> and wishes to allow a retry.
    /// Tolerant of a no-op (already <see cref="ConfirmationTokenState.Issued"/>
    /// or already <see cref="ConfirmationTokenState.Completed"/> — only returns,
    /// doesn't throw).
    /// </summary>
    Task AbandonAsync(
        string rawToken,
        string callerSubjectHash,
        CancellationToken ct);

    /// <summary>
    /// Best-effort sweep that deletes rows whose <see cref="ConfirmationTokenEntry.ExpiresAt"/>
    /// is older than <paramref name="olderThan"/>. Driven by a scheduled timer
    /// (see <c>ConfirmTokenCleanupFunction</c>) because Azure Table Storage has
    /// no native TTL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Implementations MUST be best-effort: transient storage failures during
    /// the sweep are logged and the partial-progress count returned, NEVER
    /// re-thrown. The next scheduled run picks up where this one stopped.
    /// </para>
    /// <para>
    /// Cleanup deletes rows in any state — including <see cref="ConfirmationTokenState.Completed"/>
    /// — once they fall outside the retention window. The retention is set
    /// longer than the issue TTL so the idempotent-replay window for
    /// completed tokens stays preserved across the cleanup boundary.
    /// </para>
    /// </remarks>
    /// <returns>Number of rows successfully deleted.</returns>
    Task<long> CleanupExpiredAsync(DateTimeOffset olderThan, CancellationToken ct);
}
