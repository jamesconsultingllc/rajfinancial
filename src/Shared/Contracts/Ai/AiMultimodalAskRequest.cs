namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Internal multimodal Ask request, populated after <c>multipart/form-data</c> parsing on
/// the API edge. Carries the user's question plus zero-or-more validated attachments.
/// </summary>
/// <remarks>
/// Not serialized over the wire — the wire is <c>multipart/form-data</c> on
/// <c>POST /api/ai/ask/multimodal</c>. This DTO is the parsed, validated form the
/// service layer consumes.
/// </remarks>
public sealed record AiMultimodalAskRequest
{
    /// <summary>The user's natural-language question. Validated 1..2000 chars.</summary>
    public required string Question { get; init; }

    /// <summary>
    /// Zero or more validated attachments. An empty list means the request is text-only
    /// and will route through the chat (not vision) deployment.
    /// </summary>
    public required IReadOnlyList<AiMultimodalAttachment> Attachments { get; init; }
}
