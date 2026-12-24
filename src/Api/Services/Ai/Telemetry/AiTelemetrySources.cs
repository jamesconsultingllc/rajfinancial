using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Services.Ai.Telemetry;

/// <summary>
/// The AI domain's one <see cref="ActivitySource"/> and <see cref="Meter"/>, and the guard every
/// span and measurement goes through (AB#1233).
/// </summary>
/// <remarks>
/// <para>
/// Listeners run synchronously on the thread that publishes an instrument, starts or stops a span
/// or records a value. A listener's failure is swallowed here so that it cannot replace a result,
/// an exception or a token rollback. Cancellation and fatal errors pass through.
/// </para>
/// <para>
/// This type has no static initializer that calls a listener, so no listener can poison it.
/// </para>
/// </remarks>
internal static partial class AiTelemetrySources
{
    private static readonly ConditionalWeakTable<ILogger, object> Reported = new();

    // Instruments that could not be created stay silent until restart, so each is reported.
    private static readonly ConcurrentQueue<(string Instrument, string? ErrorType)> Dropped = new();

    private static readonly Deferred<ActivitySource> Source =
        new("ActivitySource", () => new ActivitySource(ObservabilityDomains.Ai));

    internal static readonly Meter Meter = new(ObservabilityDomains.Ai);

    /// <summary>The source, or null when a listener failed as it was created.</summary>
    internal static ActivitySource? ActivitySource => Source.Value;

    /// <summary>
    /// Creates an instrument or source, or returns null when a listener fails on it. The next
    /// <see cref="Emit"/> reports that, by name and failure type.
    /// </summary>
    internal static T? TryCreate<T>(string instrument, Func<T> create)
        where T : class
    {
        try
        {
            return create();
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
            Dropped.Enqueue((instrument, error.GetType().FullName));
            return null;
        }
    }

    /// <summary>
    /// Runs one telemetry call. The first failure seen by each <paramref name="logger"/> is
    /// reported to it, by type.
    /// </summary>
    internal static void Emit(ILogger logger, Action emit)
    {
        try
        {
            emit();
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
            Report(logger, error);
        }

        while (Dropped.TryDequeue(out var dropped))
            Write(logger, dropped.ErrorType, dropped.Instrument);
    }

    /// <summary>
    /// Starts a span. Disposing the result stops it without letting a listener fail the request.
    /// </summary>
    internal static IDisposable StartSpan(ILogger logger, string name, out Activity? activity)
    {
        Activity? started = null;
        try
        {
            // Owned before Start calls the listeners, so a failing one does not leave it current.
            Emit(logger, () =>
            {
                started = ActivitySource?.CreateActivity(name, ActivityKind.Internal);
                started?.Start();
            });
        }
        catch
        {
            new Span(logger, started).Dispose();
            throw;
        }

        activity = started;
        return new Span(logger, started);
    }

    /// <summary>Reports a swallowed failure to <paramref name="logger"/>, once per logger.</summary>
    internal static void Report(ILogger logger, Exception error)
    {
        if (Reported.TryAdd(logger, logger))
            Write(logger, error.GetType().FullName, instrument: null);
    }

    private static void Write(ILogger logger, string? errorType, string? instrument)
    {
        try
        {
            LogTelemetryFailed(logger, errorType, instrument ?? "any");
        }
        catch (AggregateException logging)
        {
            // Logging wraps sink failures, so what may not be swallowed is looked for inside.
            ThrowIfNotIgnorable(logging);
        }
        catch (Exception logging) when (logging is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
            // A failing log sink is telemetry too: nowhere is left to report it.
        }
    }

    private static void ThrowIfNotIgnorable(AggregateException error)
    {
        if (!error.Flatten().InnerExceptions.All(inner => inner is not (OperationCanceledException or OutOfMemoryException
                or StackOverflowException or AccessViolationException)))
            ExceptionDispatchInfo.Throw(error);
    }

    [LoggerMessage(EventId = 8290, Level = LogLevel.Warning,
        Message = "AI telemetry failed and was ignored (errorType={ErrorType}, instrument={Instrument}). " +
                  "Further publication failures are not logged.")]
    private static partial void LogTelemetryFailed(ILogger logger, string? errorType, string instrument);

    private sealed class Span(ILogger logger, Activity? span) : IDisposable
    {
        public void Dispose()
        {
            if (span is null) return;
            try
            {
                Emit(logger, span.Dispose);
            }
            finally
            {
                // A throwing stop listener interrupts Activity's restoration of its parent.
                Emit(logger, () =>
                {
                    if (Activity.Current == span) Activity.Current = span.Parent;
                });
            }
        }
    }
}

/// <summary>
/// Creates its value on first use, once however many callers ask at the same time, and remembers
/// it, a failed creation included. Cancellation and
/// fatal errors are not remembered, so they leave no type or value broken.
/// </summary>
internal sealed class Deferred<T>(string name, Func<T> create)
    where T : class
{
    private readonly Lock creating = new();
    private T? value;
    private volatile bool created;

    internal T? Value
    {
        get
        {
            if (created) return value;

            lock (creating)
            {
                if (!created)
                {
                    value = AiTelemetrySources.TryCreate(name, create);
                    created = true;
                }

                return value;
            }
        }
    }
}
