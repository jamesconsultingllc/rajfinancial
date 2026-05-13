namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Tool-argument key constants injected into the model-visible schema of every
/// <see cref="AiToolKind.Confirm"/> tool by <c>AiConfirmFunction</c>. These
/// keys are wire contract: the model echoes them back verbatim in
/// <c>AIFunctionArguments</c>, and the confirm-tool decorator extracts them
/// before delegating to the wrapped inner tool.
/// </summary>
/// <remarks>
/// Per AGENTS.md "No Magic Strings or Numbers": typo risk in these literals
/// would silently fail a Confirm invocation as <c>NotFound</c> (anti-enum
/// surfaces as <c>AI_WRITE_REQUIRES_PREVIEW</c>) — a runtime bug with no
/// compile-time signal. Centralizing here gives Find-All-References + rename
/// safety + a single source of truth for the JSON-schema augmentation logic.
/// </remarks>
internal static class AiConfirmArgumentNames
{
    /// <summary>Raw confirmation token previously returned in the preview envelope's <c>ConfirmationToken</c> field.</summary>
    internal const string ConfirmationToken = "confirmation_token";

    /// <summary>Hex-encoded SHA-256 of the canonicalized preview payload, echoed back from the preview envelope's <c>PayloadHashSha256</c> field.</summary>
    internal const string PayloadHash = "payload_hash";
}
