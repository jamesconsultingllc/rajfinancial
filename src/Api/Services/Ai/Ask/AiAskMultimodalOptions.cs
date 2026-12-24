namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Bound from configuration section <c>Ai:Safety:Multimodal</c>. Controls byte/count
/// limits, the MIME allow-list, and the attachment gate for
/// <c>POST /api/ai/ask/multimodal</c>. (AB#688, AB#1137)
/// </summary>
public sealed class AiAskMultimodalOptions
{
    /// <summary>Configuration section path.</summary>
    public const string SectionName = "Ai:Safety:Multimodal";

    /// <summary>
    /// Only an explicit <c>true</c> enables Ask attachments. Bind the raw setting so that
    /// malformed values keep attachments off without preventing text-only requests. (AB#1137)
    /// </summary>
    /// <remarks>
    /// Leave <c>Ai__Safety__Multimodal__AllowAttachments</c> unset in every environment
    /// until AB#1128's handling is implemented and verified with an authorized caller.
    /// </remarks>
    internal string? AllowAttachments { get; set; }

    internal bool AttachmentsEnabled =>
        string.Equals(AllowAttachments, bool.TrueString, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Maximum size of any single attachment, in bytes. Default: 10 MiB.
    /// </summary>
    public long MaxAttachmentBytes { get; set; } = 10L * 1024L * 1024L;

    /// <summary>
    /// Maximum sum of all attachment bytes in one request. Default: 25 MiB.
    /// </summary>
    public long MaxTotalBytes { get; set; } = 25L * 1024L * 1024L;

    /// <summary>
    /// Maximum number of attachments per request. Default: 5.
    /// </summary>
    public int MaxAttachmentCount { get; set; } = 5;

    /// <summary>
    /// Allow-list of accepted IANA media types. All comparisons are case-insensitive on
    /// the type/subtype pair only — parameters (e.g. <c>; charset=...</c>) are stripped
    /// before matching. Defaults cover the modalities the configured vision deployments
    /// actually accept.
    /// </summary>
    public IList<string> AllowedMediaTypes { get; set; } =
    [
        "image/png",
        "image/jpeg",
        "image/gif",
        "image/webp",
        "application/pdf",
    ];
}
