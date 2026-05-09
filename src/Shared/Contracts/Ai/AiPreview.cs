using System.Text.Json;

namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Public preview envelope returned to clients when a write-intent AI tool
/// (Kind=WritePreview) is invoked. Carries the structured payload the model
/// proposes to write plus an opaque <see cref="ConfirmationToken"/> the user
/// must present back to <c>POST /api/ai/safety/confirm</c> (PR-C) to actually
/// execute the write (B2 AC4 / AC5 — AB#657 #658 #659).
/// </summary>
/// <remarks>
/// <para>
/// <b>Wire format.</b> JSON only — never MemoryPack-serialized. The
/// <see cref="Payload"/> is a <see cref="JsonElement"/> by design: each
/// preview tool declares its own typed payload via
/// <c>AiToolDescriptor.PreviewPayloadType</c>, but the public envelope must
/// carry any of those shapes uniformly. MemoryPack does not handle
/// <see cref="JsonElement"/> reliably, and the preview/confirm path is a
/// browser-facing endpoint where JSON is the natural encoding anyway.
/// </para>
/// <para>
/// <b>Token semantics.</b> <see cref="ConfirmationToken"/> is a 256-bit
/// cryptographically random string (base64url). Treat it as a bearer secret:
/// the client MUST present it back to confirm; the server MUST NOT log it,
/// echo it in error messages, or persist the raw token (storage holds only
/// SHA256(token)). TTL is governed by
/// <c>AiSafetyOptions.ConfirmTokenTtl</c>.
/// </para>
/// <para>
/// <b>Hash binding.</b> <see cref="PayloadHashSha256"/> is the SHA256 of the
/// canonicalized <see cref="Payload"/> bytes, returned to the client purely
/// as a debugging aid. The server re-hashes whatever the client presents at
/// confirm time and rejects on mismatch — never trusts the client-supplied
/// hash for authorization.
/// </para>
/// </remarks>
public sealed record AiPreview
{
    /// <summary>
    /// The opaque confirmation token. Bearer secret — present unchanged at
    /// confirm time; never log, echo, or store the raw value server-side.
    /// </summary>
    public required string ConfirmationToken { get; init; }

    /// <summary>
    /// The structured payload the model proposes to write. Shape is defined
    /// by the originating preview tool's
    /// <c>AiToolDescriptor.PreviewPayloadType</c>. Clients deserialize
    /// against the appropriate typed schema.
    /// </summary>
    public required JsonElement Payload { get; init; }

    /// <summary>
    /// Hex-encoded SHA256 of the canonicalized payload bytes. Returned for
    /// client-side debugging only — the server NEVER trusts the
    /// client-supplied hash; it re-canonicalizes the payload presented at
    /// confirm time.
    /// </summary>
    public required string PayloadHashSha256 { get; init; }

    /// <summary>UTC timestamp the token was issued.</summary>
    public required DateTimeOffset IssuedAt { get; init; }

    /// <summary>
    /// UTC timestamp after which the token is no longer accepted. Equal to
    /// <see cref="IssuedAt"/> + <c>AiSafetyOptions.ConfirmTokenTtl</c>.
    /// </summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>
    /// The (scope, name) of the Confirm tool the client should target when
    /// submitting <see cref="AiConfirmation"/>. Lets the UI render an
    /// accurate "About to: {scope}.{name}" prompt without parsing the
    /// payload itself.
    /// </summary>
    public required string ConfirmToolScope { get; init; }

    /// <summary>The Confirm tool name within <see cref="ConfirmToolScope"/>.</summary>
    public required string ConfirmToolName { get; init; }
}
