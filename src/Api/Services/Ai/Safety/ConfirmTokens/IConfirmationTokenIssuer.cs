using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Issues confirmation tokens for write-preview AI tools (B2 AC4 — AB#657).
/// Wraps the structured payload returned by a <see cref="AiToolKind.WritePreview"/>
/// tool's inner <see cref="AIFunction"/> into the public
/// <see cref="AiPreview"/> envelope, computing the canonical
/// <c>PayloadHashSha256</c>, persisting a row in
/// <see cref="IConfirmationTokenStore"/>, and returning the
/// envelope ready for the chat-client to surface to the model.
/// </summary>
/// <remarks>
/// <para>
/// Single producer of confirmation-token rows for tool-issued previews.
/// Centralizing the canonicalization + hashing flow guarantees parity with
/// <c>AiConfirmFunction</c>'s verification path.
/// </para>
/// <para>
/// Tool registry/composition keeps this internal: only
/// <see cref="SafetyAIFunction"/> calls
/// <see cref="IssueAsync"/> after the wrapped inner tool returns.
/// </para>
/// </remarks>
internal interface IConfirmationTokenIssuer
{
    /// <summary>
    /// Builds an <see cref="AiPreview"/> for the supplied write-preview tool's
    /// raw payload, persisting the underlying confirmation-token row.
    /// </summary>
    /// <param name="previewDescriptor">
    /// The descriptor of the <see cref="AiToolKind.WritePreview"/> tool that
    /// produced <paramref name="rawPayload"/>. Must declare a non-null
    /// <see cref="AiToolDescriptor.PreviewPayloadType"/> and
    /// <see cref="AiToolDescriptor.ConfirmToolName"/>.
    /// </param>
    /// <param name="rawPayload">
    /// The structured payload value returned by the inner write-preview tool.
    /// Must be one of: (a) a <see cref="JsonElement"/> already serialized by
    /// the SDK (the typical path when the inner tool is wrapped via
    /// <c>AIFunctionFactory.Create</c>), or (b) a non-null POCO assignable to
    /// <see cref="AiToolDescriptor.PreviewPayloadType"/> (the typical path
    /// for direct invocations and tests). The implementation Clones the
    /// element on path (a) so the resulting <see cref="AiPreview"/> outlives
    /// the source <see cref="JsonDocument"/>; on path (b) it serializes
    /// using <see cref="JsonSerializerDefaults.Web"/>.
    /// </param>
    /// <param name="callerSubjectHash">
    /// Base64url-encoded SHA-256 (43 chars, no padding) of the authenticated
    /// principal's subject id, already hashed upstream by
    /// <c>CallerSubjectHasher</c>. Not hex; do not validate as such.
    /// </param>
    /// <param name="entityId">
    /// Optional entity id binding the token to a specific entity (e.g.,
    /// householdId). When non-null, <c>AiConfirmFunction</c> verifies the
    /// authenticated principal still owns the entity at confirm time.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The fully populated <see cref="AiPreview"/> the model returns to the
    /// caller. The raw token leaves the issuance path exactly once via
    /// <see cref="AiPreview.ConfirmationToken"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="previewDescriptor"/> is not a
    /// <see cref="AiToolKind.WritePreview"/> with a non-null
    /// <see cref="AiToolDescriptor.PreviewPayloadType"/> and
    /// <see cref="AiToolDescriptor.ConfirmToolName"/>, or when
    /// <paramref name="rawPayload"/> is null. Indicates a programmer error
    /// in tool registration or in the inner tool's return shape; never a
    /// user-facing condition.
    /// </exception>
    Task<AiPreview> IssueAsync(
        AiToolDescriptor previewDescriptor,
        object? rawPayload,
        string callerSubjectHash,
        string? entityId,
        CancellationToken ct);
}
