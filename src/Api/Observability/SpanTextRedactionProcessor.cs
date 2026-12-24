using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using OpenTelemetry;
using RajFinancial.Api.Middleware;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Removes provider-chosen tool call IDs, and exception text from spans this application does not write itself (AB#1320): library
///     instrumentation, and the <c>execute_tool</c> span of Microsoft.Extensions.AI, which puts a
///     tool's exception message in its status. Exception events a library adds to any span are
///     replaced by ones that carry the type and nothing else.
/// </summary>
/// <remarks>
///     This application's own spans set only fixed descriptions and type names. It has to be added
///     before the exporters, which read the span after it.
/// </remarks>
internal sealed class SpanTextRedactionProcessor : BaseProcessor<Activity>
{
    private const string ERROR_TYPE_TAG = "error.type";
    private const string EXCEPTION_EVENT = "exception";
    private const string EXCEPTION_MESSAGE_TAG = "exception.message";
    private const string REDACTED = "[redacted]";
    private const string TOOL_CALL_ID_TAG = "gen_ai.tool.call.id";
    private const string OPERATION_TAG = "gen_ai.operation.name";
    private const string TOOL_OPERATION = "execute_tool";

    // The tags of the events this application built itself. An event copies its tags as it is made,
    // and every copy of the event shares that one object.
    private static readonly ConditionalWeakTable<object, object?> Redacted = new();

    // An activity has no way to remove or replace an event, so its list is reached directly.
    [SuppressMessage("Major Code Smell", "S3011",
        Justification = "The only way to take an exception's text off a span before it is exported.")]
    private static readonly FieldInfo? Events =
        typeof(Activity).GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Marks an exception event built from a <see cref="RedactedException" />, to be kept.</summary>
    internal static void MarkRedacted(ActivityEvent recorded) => Redacted.AddOrUpdate(recorded.Tags, null);

    public override void OnEnd(Activity data)
    {
        data.SetTag(EXCEPTION_MESSAGE_TAG, null);
        // Chosen by the provider or its model, so it is their text, not an ID of ours.
        data.SetTag(TOOL_CALL_ID_TAG, null);
        RedactExceptionEvents(data);

        if (data.StatusDescription is not null && !IsOwnText(data))
            data.SetStatus(data.Status, data.GetTagItem(ERROR_TYPE_TAG)?.ToString());
    }

    private static void RedactExceptionEvents(Activity span)
    {
        var events = span.Events.ToList();
        if (!events.Exists(HoldsText))
            return;

        if (Events is null)
        {
            // Fail closed: a span whose events cannot be rewritten is not exported.
            span.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            return;
        }

        Events.SetValue(span, null);
        foreach (var item in events)
            span.AddEvent(HoldsText(item) ? TypeOnly(item) : item);
    }

    private static bool HoldsText(ActivityEvent item) =>
        item.Name == EXCEPTION_EVENT && !Redacted.TryGetValue(item.Tags, out _);

    private static ActivityEvent TypeOnly(ActivityEvent item)
    {
        var type = item.Tags.FirstOrDefault(tag => tag.Key == MiddlewareTelemetry.ExceptionTypeTag).Value;
        return new ActivityEvent(EXCEPTION_EVENT, item.Timestamp, new ActivityTagsCollection
        {
            [MiddlewareTelemetry.ExceptionTypeTag] = type,
            // The Azure Monitor exporter drops an exception event without a message.
            [EXCEPTION_MESSAGE_TAG] = type ?? REDACTED,
        });
    }

    private static bool IsOwnText(Activity span) =>
        span.Source.Name.StartsWith("RajFinancial.", StringComparison.Ordinal)
        && !Equals(span.GetTagItem(OPERATION_TAG), TOOL_OPERATION);
}
