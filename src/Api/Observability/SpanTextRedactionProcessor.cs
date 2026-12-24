using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using RajFinancial.Api.Middleware;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Keeps exception text off spans (AB#1320). While it lives, what
///     <see cref="Activity.AddException" /> records is redacted as it is recorded. As each span ends
///     it removes provider-chosen tool call IDs and the text on spans this application does not write
///     itself: library instrumentation, and the <c>execute_tool</c> span of Microsoft.Extensions.AI,
///     which puts a tool's exception message in its status. A span that still has an exception event
///     of another shape is not exported.
/// </summary>
/// <remarks>
///     This application's own spans set only fixed descriptions and type names. It has to be added
///     before the exporters, which read the span after it. A processor that ignores
///     <see cref="Activity.Recorded" /> still sees a span that is not exported.
/// </remarks>
internal sealed partial class SpanTextRedactionProcessor : BaseProcessor<Activity>
{
    private const string ERROR_TYPE_TAG = "error.type";
    private const string TOOL_CALL_ID_TAG = "gen_ai.tool.call.id";
    private const string OPERATION_TAG = "gen_ai.operation.name";
    private const string TOOL_OPERATION = "execute_tool";
    private const int MAX_LOGGED_SOURCES = 32;

    private readonly ILogger logger;
    private readonly ActivityListener recorder = ExceptionEvents.Recorder();
    private readonly HashSet<string> loggedSources = new(StringComparer.Ordinal);

    public SpanTextRedactionProcessor(ILogger<SpanTextRedactionProcessor> logger)
    {
        this.logger = logger;
        ActivitySource.AddActivityListener(recorder);
    }

    public override void OnEnd(Activity data)
    {
        data.SetTag(ExceptionEvents.MessageTag, null);
        // Chosen by the provider or its model, so it is their text, not an ID of ours.
        data.SetTag(TOOL_CALL_ID_TAG, null);

        if (data.StatusDescription is not null && !IsOwnText(data))
            data.SetStatus(data.Status, data.GetTagItem(ERROR_TYPE_TAG)?.ToString());

        if (data.Recorded && HasUnredactedException(data))
            Drop(data);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            recorder.Dispose();

        base.Dispose(disposing);
    }

    private static bool HasUnredactedException(Activity span)
    {
        foreach (var item in span.EnumerateEvents())
        {
            if (item.Name == ExceptionEvents.Name && !ExceptionEvents.IsRedacted(item))
                return true;
        }

        return false;
    }

    // An activity has no way to remove or replace an event, so the whole span is held back.
    private void Drop(Activity span)
    {
        span.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;

        var source = span.Source.Name;
        bool first;
        bool named;
        lock (loggedSources)
        {
            first = loggedSources.Count < MAX_LOGGED_SOURCES && loggedSources.Add(source);
            // Sources past the bound share one value, so the metric stays small too.
            named = first || loggedSources.Contains(source);
        }

        MiddlewareTelemetry.RecordDroppedSpan(named ? source : "other");
        if (first)
            LogDroppedSpan(source);
    }

    private static bool IsOwnText(Activity span) =>
        span.Source.Name.StartsWith("RajFinancial.", StringComparison.Ordinal)
        && !Equals(span.GetTagItem(OPERATION_TAG), TOOL_OPERATION);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "A span from {ActivitySource} had an exception event that was not redacted and was not exported. " +
                  "Further spans from this source are counted, not logged.")]
    private partial void LogDroppedSpan(string activitySource);
}
