namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>Discrete claim outcomes for <see cref="ConfirmTokenClaimResult"/>.</summary>
internal enum ConfirmTokenClaimKind
{
    /// <summary>Default — invalid.</summary>
    Unknown = 0,

    /// <summary>Token transitioned <c>Issued → InFlight</c>; caller may execute the write.</summary>
    Granted = 1,

    /// <summary>Token already in <see cref="ConfirmationTokenState.Completed"/>; <c>Entry</c> carries the cached result for idempotent replay.</summary>
    AlreadyCompleted = 2,

    /// <summary>Token currently <see cref="ConfirmationTokenState.InFlight"/> within the grace window. Caller should retry briefly.</summary>
    InFlight = 3,

    /// <summary>Token <see cref="ConfirmationTokenState.InFlight"/> past grace — previous attempt's outcome unknown. Surfaces as <c>AI_CONFIRM_EXECUTION_INCOMPLETE</c>; NEVER silently re-executes.</summary>
    ExecutionIncomplete = 4,

    /// <summary>Presented payload's SHA256 does not match the bound hash. Surfaced at the HTTP boundary as the generic <c>AI_WRITE_REQUIRES_PREVIEW</c> per the anti-enumeration policy below; only operational logs distinguish it.</summary>
    HashMismatch = 5,

    /// <summary>Caller's subject hash does not match the issuer's. Surface as generic preview-required.</summary>
    CallerMismatch = 6,

    /// <summary>Token expired (now &gt; <see cref="ConfirmationTokenEntry.ExpiresAt"/>). Surfaces as <c>AI_CONFIRM_TOKEN_EXPIRED</c>.</summary>
    Expired = 7,

    /// <summary>No row found for the presented token. Surface as generic preview-required.</summary>
    NotFound = 8,
}

/// <summary>
/// Outcome of an <c>IConfirmationTokenStore.ClaimAsync</c> call. A discriminated
/// union — exactly one factory method maps to each outcome. The store NEVER
/// throws for expected business outcomes; throws are reserved for storage
/// failures (transient, infra).
/// </summary>
/// <remarks>
/// <para>
/// <b>Anti-enumeration:</b> callers MUST surface <see cref="ConfirmTokenClaimKind.NotFound"/>,
/// <see cref="ConfirmTokenClaimKind.CallerMismatch"/>, and <see cref="ConfirmTokenClaimKind.HashMismatch"/> as a
/// SINGLE generic error code (<c>AI_WRITE_REQUIRES_PREVIEW</c>) at the HTTP
/// boundary; only operational logs distinguish them. This prevents an
/// attacker from enumerating valid tokens by probing error codes.
/// </para>
/// </remarks>
internal sealed record ConfirmTokenClaimResult
{
    /// <summary>Outcome discriminator.</summary>
    public required ConfirmTokenClaimKind Outcome { get; init; }

    /// <summary>The claimed entry on <see cref="ConfirmTokenClaimKind.Granted"/> or <see cref="ConfirmTokenClaimKind.AlreadyCompleted"/>; null otherwise.</summary>
    public ConfirmationTokenEntry? Entry { get; init; }

    public static ConfirmTokenClaimResult Granted(ConfirmationTokenEntry entry) => new() { Outcome = ConfirmTokenClaimKind.Granted, Entry = entry };
    public static ConfirmTokenClaimResult AlreadyCompleted(ConfirmationTokenEntry entry) => new() { Outcome = ConfirmTokenClaimKind.AlreadyCompleted, Entry = entry };
    public static ConfirmTokenClaimResult InFlightResult() => new() { Outcome = ConfirmTokenClaimKind.InFlight };
    public static ConfirmTokenClaimResult ExecutionIncomplete() => new() { Outcome = ConfirmTokenClaimKind.ExecutionIncomplete };
    public static ConfirmTokenClaimResult HashMismatch() => new() { Outcome = ConfirmTokenClaimKind.HashMismatch };
    public static ConfirmTokenClaimResult CallerMismatch() => new() { Outcome = ConfirmTokenClaimKind.CallerMismatch };
    public static ConfirmTokenClaimResult Expired() => new() { Outcome = ConfirmTokenClaimKind.Expired };
    public static ConfirmTokenClaimResult NotFound() => new() { Outcome = ConfirmTokenClaimKind.NotFound };
}
