using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace RajFinancial.Api.Services.Ai.Telemetry;

/// <summary>
/// Centralized OpenTelemetry primitives for AI tool-call observability.
/// </summary>
/// <remarks>
/// <para>
/// Per AGENTS.md "Centralized Interceptor Only": there is exactly one
/// <see cref="ActivitySource"/> + <see cref="Meter"/> for AI domain telemetry, held by
/// <see cref="AiTelemetrySources"/>; per-tool
/// metric counters are NOT scattered across services. Cardinality is kept low —
/// metric tags are limited to <c>tool.name</c>, <c>tool.scope</c>, <c>tool.outcome</c>.
/// Schema fragments and redacted argument previews are emitted as structured
/// activity events, never as metric labels.
/// </para>
/// <para>
/// An instrument is null when publishing it failed; it stays so until the process restarts.
/// </para>
/// <para>
/// Activity span name is the stable string <c>Ai.ToolCall</c> with tags — never
/// <c>Ai.ToolCall.{toolName}</c>, which would explode trace aggregation cardinality.
/// </para>
/// </remarks>
internal static class AiToolTelemetry
{
    internal const string SpanName = "Ai.ToolCall";

    internal const string TagToolName = "tool.name";
    internal const string TagToolScope = "tool.scope";
    internal const string TagToolOutcome = "tool.outcome";
    internal const string TagErrorType = "error.type";

    internal const string OutcomeSuccess = "success";
    internal const string OutcomeError = "error";
    internal const string OutcomeCancelled = "cancelled";

    internal const string EventArgsRedacted = "tool.arguments.redacted";
    internal const string EventToolException = "tool.exception";

    internal static ActivitySource? ActivitySource => AiTelemetrySources.ActivitySource;
    internal static readonly Meter Meter = AiTelemetrySources.Meter;

    internal static Counter<long>? ToolInvocations => ToolInvocationsDeferred.Value;

    private static readonly Deferred<Counter<long>> ToolInvocationsDeferred = new("ai.tool.invocations.count", () =>
        Meter.CreateCounter<long>("ai.tool.invocations.count", description: "AI tool invocations."));

    internal static Histogram<double>? ToolDurationMs => ToolDurationMsDeferred.Value;

    private static readonly Deferred<Histogram<double>> ToolDurationMsDeferred = new("ai.tool.duration.ms", () =>
        Meter.CreateHistogram<double>("ai.tool.duration.ms", unit: "ms", description: "AI tool invocation duration."));
}
