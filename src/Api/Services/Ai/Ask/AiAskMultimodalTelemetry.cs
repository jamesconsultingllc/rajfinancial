using System.Diagnostics;
using System.Diagnostics.Metrics;
using RajFinancial.Api.Services.Ai.Telemetry;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Per-request telemetry primitives for <c>POST /api/ai/ask/multimodal</c>. Re-exposes
/// (NOT re-declares) <see cref="AiToolTelemetry.ActivitySource"/> and
/// <see cref="AiToolTelemetry.Meter"/> per the codebase convention — a single
/// <c>RajFinancial.Api.Ai</c> Meter/Source instance is owned by
/// <see cref="AiToolTelemetry"/> and aliased here so callers don't import the
/// Telemetry namespace directly. (AB#688)
/// </summary>
internal static class AiAskMultimodalTelemetry
{
    internal const string SpanName = "Ai.Ask.Multimodal";

    internal const string TagCapabilityProfile = "ai.capability_profile";
    internal const string TagAttachmentCount = "ai.attachment.count";
    internal const string TagAttachmentKinds = "ai.attachment.kinds";
    internal const string TagOutcome = "ai.ask.multimodal.outcome";

    internal const string OutcomeSuccess = "success";
    internal const string OutcomeRejected = "rejected";

    internal const string TagErrorCode = "ai.ask.multimodal.error_code";

    internal static readonly ActivitySource ActivitySource = AiToolTelemetry.ActivitySource;
    internal static readonly Meter Meter = AiToolTelemetry.Meter;

    /// <summary>
    /// Per-request terminal-outcome counter. Always tagged with <see cref="TagOutcome"/>.
    /// Success increments add <see cref="TagCapabilityProfile"/>,
    /// <see cref="TagAttachmentCount"/>, and <see cref="TagAttachmentKinds"/>;
    /// rejected increments add <see cref="TagErrorCode"/> (covering auth, parser
    /// rejections, and downstream service failures). Rate-limit rejections (429)
    /// are emitted by <c>RateLimitingMiddleware</c> via its own counter and are
    /// intentionally NOT double-counted here.
    /// </summary>
    internal static readonly Counter<long> Requests = Meter.CreateCounter<long>(
        "ai.ask.multimodal.requests.count",
        description: "Multimodal Ask requests. Always tagged with outcome; success adds capability_profile/attachment.count/attachment.kinds, rejected adds error_code.");
}
