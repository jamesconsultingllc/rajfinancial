using System.Diagnostics;
using System.Runtime.CompilerServices;
using RajFinancial.Api.Middleware;

namespace RajFinancial.Api.Observability;

/// <summary>
///     The one shape an <c>exception</c> event may have on a span (AB#1320): the exception's type and
///     the redacted message and stack frames of its <see cref="RedactedException" />.
/// </summary>
internal static class ExceptionEvents
{
    internal const string Name = "exception";
    internal const string MessageTag = "exception.message";
    private const string STACK_TRACE_TAG = "exception.stacktrace";
    private const int TAG_COUNT = 3;

    // The stack trace and message strings built here. An event copies its tags as it is made, but
    // keeps the same strings, so they tell an event of ours from one that only looks like it.
    private static readonly ConditionalWeakTable<string, string> Built = new();

    /// <summary>The tags of the event that stands for <paramref name="error" />.</summary>
    internal static KeyValuePair<string, object?>[] Tags(Exception error)
    {
        var redacted = RedactedException.From(error);
        var message = redacted.Message;
        var frames = redacted.ToString();
        Built.AddOrUpdate(frames, message);
        return
        [
            new(MiddlewareTelemetry.ExceptionTypeTag, error.GetType().FullName),
            // The Azure Monitor exporter drops an exception event without a message.
            new(MessageTag, message),
            new(STACK_TRACE_TAG, frames),
        ];
    }

    /// <summary>Whether <paramref name="item" /> carries these tags and nothing else.</summary>
    internal static bool IsRedacted(ActivityEvent item)
    {
        var count = 0;
        object? message = null;
        object? frames = null;
        foreach (var tag in item.EnumerateTagObjects())
        {
            count++;
            if (tag.Key == MessageTag)
                message = tag.Value;
            else if (tag.Key == STACK_TRACE_TAG)
                frames = tag.Value;
        }

        return count == TAG_COUNT
               && frames is string trace
               && Built.TryGetValue(trace, out var built)
               && ReferenceEquals(built, message);
    }

    /// <summary>
    ///     A listener that rewrites what <see cref="Activity.AddException" /> is about to store, on any
    ///     activity in the process. It has no sampling callback, so it causes no activity to be made.
    /// </summary>
    internal static ActivityListener Recorder() => new()
    {
        ShouldListenTo = static _ => true,
        ExceptionRecorder = static (Activity _, Exception error, ref TagList tags) =>
        {
            // Whatever the caller passed is dropped with the rest: it can hold the same text.
            tags.Clear();
            foreach (var tag in Tags(error))
                tags.Add(tag);
        },
    };
}
