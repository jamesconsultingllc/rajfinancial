namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Persisted row representing one confirmation token. Stored under
/// <c>PartitionKey = callerSubjectHash[:32]</c> (just the prefix; <see cref="CallerSubjectHash"/>
/// is already a SHA256 of the caller subject — see that property's remarks),
/// <c>RowKey = sha256(rawToken)</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Security:</b> the raw token is NEVER persisted. Lookups are by
/// <see cref="TokenSha256"/> only; a leaked database does not yield bearer tokens.
/// </para>
/// <para>
/// <b>Identity binding:</b> <see cref="CallerSubjectHash"/> is checked at
/// claim time. Cross-user replay surfaces as the generic
/// <c>AI_WRITE_REQUIRES_PREVIEW</c> (anti-enumeration); we do NOT distinguish
/// "wrong caller" from "no such token" in error responses.
/// </para>
/// <para>
/// <b>Payload binding:</b> <see cref="PayloadHashSha256"/> is recomputed from
/// the canonicalized payload presented at claim time and compared verbatim;
/// mismatch → surfaced at the HTTP boundary as the generic
/// <c>AI_WRITE_REQUIRES_PREVIEW</c> per the anti-enumeration policy on
/// <see cref="ConfirmTokenClaimResult"/>; only operational logs distinguish
/// the underlying <c>AI_CONFIRM_PREVIEW_HASH_MISMATCH</c> cause.
/// </para>
/// </remarks>
internal sealed record ConfirmationTokenEntry
{
    /// <summary>SHA256 of the raw token, hex-encoded lowercase. Row key.</summary>
    public required string TokenSha256 { get; init; }

    /// <summary>
    /// SHA256 of the authenticated principal's stable subject id; bound at
    /// preview-issue time. Used to scope rows AND verify the claimer matches
    /// the issuer.
    /// </summary>
    public required string CallerSubjectHash { get; init; }

    /// <summary>The originating WritePreview tool's scope.</summary>
    public required string ToolScope { get; init; }

    /// <summary>The originating WritePreview tool's name.</summary>
    public required string ToolName { get; init; }

    /// <summary>
    /// SHA256 of the canonicalized preview payload bytes, hex-encoded
    /// lowercase. Verified at claim time against the recanonicalized presented
    /// payload — mismatch → hash-mismatch reject.
    /// </summary>
    public required string PayloadHashSha256 { get; init; }

    /// <summary>
    /// Optional entity id this preview is bound to (e.g., householdId, accountId).
    /// Surfaced for tool dispatchers that need to gate on it; the registry's
    /// EntityScope check still runs independently.
    /// </summary>
    public string? EntityId { get; init; }

    /// <summary>Lifecycle state. See <see cref="ConfirmationTokenState"/>.</summary>
    public required ConfirmationTokenState State { get; init; }

    /// <summary>UTC timestamp the token was issued.</summary>
    public required DateTimeOffset IssuedAt { get; init; }

    /// <summary>UTC timestamp after which claims fail with token-expired.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>UTC timestamp the row most recently transitioned to <see cref="ConfirmationTokenState.InFlight"/>.</summary>
    public DateTimeOffset? InFlightSince { get; init; }

    /// <summary>
    /// JSON-serialized completed result, populated when <see cref="State"/> is
    /// <see cref="ConfirmationTokenState.Completed"/>. Returned verbatim on
    /// idempotent replay.
    /// </summary>
    public string? ResultPayloadJson { get; init; }

    /// <summary>
    /// Storage-layer concurrency token (Azure Table ETag). Null for the
    /// InMemory backend; surfaced here so the abstraction is uniform across
    /// implementations.
    /// </summary>
    public string? ETag { get; init; }
}
