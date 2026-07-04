using Microsoft.Extensions.Logging;

namespace RajFinancial.Client.Core.Services.Api;

/// <summary>
/// Source-generated logging for <see cref="MemoryPackApiClient"/>.
/// </summary>
/// <remarks>
/// <para>
/// The client owns EventId range 30000-39999 (the Client.Core reservation per
/// <c>ClientObservabilityDomains</c>). Within that, <see cref="MemoryPackApiClient"/>
/// allocates sub-ranges by feature area:
/// </para>
/// <list type="bullet">
///   <item><description>30000-30099 — core request pipeline (success, non-success status, transport, deserialization, token acquisition).</description></item>
///   <item><description>30200-30209 — AI ask vertical (currently reuses the core entries; reserved for future ask-specific events such as citation-count histograms or server-side fallback signals).</description></item>
/// </list>
/// </remarks>
public sealed partial class MemoryPackApiClient
{
    [LoggerMessage(EventId = 30000, Level = LogLevel.Debug,
        Message = "API request to {RelativeUri} succeeded ({BytesRead} bytes)")]
    private partial void LogRequestOk(string relativeUri, int bytesRead);

    [LoggerMessage(EventId = 30001, Level = LogLevel.Warning,
        Message = "API request to {RelativeUri} returned non-success status {StatusCode}")]
    private partial void LogNonSuccessStatus(int statusCode, string relativeUri);

    [LoggerMessage(EventId = 30002, Level = LogLevel.Error,
        Message = "API request to {RelativeUri} failed with a transport error")]
    private partial void LogHttpRequestFailed(Exception ex, string relativeUri);

    [LoggerMessage(EventId = 30003, Level = LogLevel.Error,
        Message = "MemoryPack deserialization failed for response from {RelativeUri}")]
    private partial void LogDeserializationFailed(Exception ex, string relativeUri);

    [LoggerMessage(EventId = 30004, Level = LogLevel.Error,
        Message = "Access token acquisition failed for scope {Scope}")]
    private partial void LogTokenAcquisitionFailed(Exception ex, string scope);

    // AI ask path — EventIds 30200-30209 reserved for the ask vertical.
    // Currently the ask method routes through the shared SendJsonAsync helper,
    // which reuses LogRequestOk / LogNonSuccessStatus / LogHttpRequestFailed
    // above (so we get free coverage). Reserved here for future ask-specific
    // events (e.g., citation-count histograms, server-side fallback signals).
}
