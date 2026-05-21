namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// One attachment supplied to <c>POST /api/ai/ask/multimodal</c> after multipart parsing
/// + validation. Internal contract — not serialized over the wire (the wire uses
/// <c>multipart/form-data</c>; the bytes arrive on a binary form part).
/// </summary>
/// <param name="FileName">
/// Original filename from the <c>Content-Disposition</c> header. Diagnostic only — never
/// trusted for routing or storage. May be null/empty if the client omitted it.
/// </param>
/// <param name="MediaType">
/// Lower-case IANA media type (e.g., <c>image/png</c>, <c>application/pdf</c>). Already
/// validated against the configured allow-list by <c>MultimodalRequestParser</c>; consumers
/// can treat this as trusted within the request scope.
/// </param>
/// <param name="Bytes">
/// Decoded binary payload. Length already validated against the per-attachment and total
/// size limits.
/// </param>
public sealed record AiMultimodalAttachment(
    string? FileName,
    string MediaType,
    ReadOnlyMemory<byte> Bytes);
