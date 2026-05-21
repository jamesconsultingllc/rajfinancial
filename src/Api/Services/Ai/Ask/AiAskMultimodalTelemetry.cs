using System.Diagnostics;
using System.Diagnostics.Metrics;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Per-request telemetry primitives for <c>POST /api/ai/ask/multimodal</c>. Shares the
/// AI domain meter/source name (<see cref="ObservabilityDomains.Ai"/>) per AGENTS.md
/// "Centralized Interceptor Only" rule. (AB#688)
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

    internal static readonly ActivitySource ActivitySource = new(ObservabilityDomains.Ai);
    internal static readonly Meter Meter = new(ObservabilityDomains.Ai);

    /// <summary>
    /// Per-request counter. Tagged with <see cref="TagOutcome"/> on every increment;
    /// success increments add <see cref="TagCapabilityProfile"/>, <see cref="TagAttachmentCount"/>,
    /// and <see cref="TagAttachmentKinds"/>; rejected increments add <see cref="TagErrorCode"/>.
    /// </summary>
    internal static readonly Counter<long> Requests = Meter.CreateCounter<long>(
        "ai.ask.multimodal.requests.count",
        description: "Multimodal Ask requests grouped by capability profile, attachment kinds, and outcome.");
}
