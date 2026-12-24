using System.Text.Json;

namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Public confirmation request body. Submitted by the client to
/// <c>POST /api/ai/safety/confirm</c> (PR-C) to actually execute a write
/// previously previewed via a Kind=WritePreview tool. Carries the opaque
/// token issued in <see cref="AiPreview"/> and a re-presentation of the
/// structured payload the user is approving.
/// </summary>
/// <remarks>
/// <para>
/// <b>Wire format.</b> JSON only — never MemoryPack. Mirrors
/// <see cref="AiPreview"/>. The <see cref="Payload"/> is a
/// <see cref="JsonElement"/> for the same shape-uniformity reasons.
/// </para>
/// <para>
/// <b>Hash check.</b> The server canonicalizes the presented
/// <see cref="Payload"/> and compares its SHA256 against the hash bound at
/// preview-issue time. Mismatch → surfaced at the HTTP boundary as the
/// generic <c>AI_WRITE_REQUIRES_PREVIEW</c> per the anti-enumeration policy
/// (only operational logs surface the underlying
/// <c>AI_CONFIRM_PREVIEW_HASH_MISMATCH</c> cause).
/// This prevents the user from being tricked into approving a substituted
/// payload by re-using a token issued for a different write.
/// </para>
/// <para>
/// <b>Identity check.</b> The server re-derives the caller subject hash
/// from the authenticated principal and compares against the hash bound at
/// preview-issue time. Cross-user replay surfaces as the generic
/// <c>AI_WRITE_REQUIRES_PREVIEW</c> (NOT a token-existence diagnostic) so
/// an attacker cannot enumerate valid tokens.
/// </para>
/// </remarks>
public sealed record AiConfirmation
{
    /// <summary>The bearer token from <see cref="AiPreview.ConfirmationToken"/>.</summary>
    public required string ConfirmationToken { get; init; }

    /// <summary>
    /// The structured payload the user is confirming. Must canonicalize to
    /// the same SHA256 the preview-issue path bound to the token.
    /// </summary>
    public required JsonElement Payload { get; init; }
}
