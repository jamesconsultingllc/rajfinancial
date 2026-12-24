using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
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
    private static readonly Deferred<ActivitySource> Source =
        new(() => new ActivitySource(ObservabilityDomains.Ai));

    internal static readonly Meter Meter = new(ObservabilityDomains.Ai);

    /// <summary>The source, or null when a listener failed as it was created.</summary>
    internal static ActivitySource? ActivitySource => Source.Value;

    /// <summary>Creates an instrument or source, or returns null when a listener fails on it.</summary>
    internal static T? TryCreate<T>(Func<T> create)
        where T : class
    {
        try
        {
            return create();
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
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

    private static void Report(ILogger logger, Exception error)
    {
        if (!Reported.TryAdd(logger, logger))
            return;

        try
        {
            LogTelemetryFailed(logger, error.GetType().FullName);
        }
        catch (Exception logging) when (logging is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
            // A failing log sink is telemetry too: nowhere is left to report it.
        }
    }

    [LoggerMessage(EventId = 8290, Level = LogLevel.Warning,
        Message = "AI telemetry failed and was ignored (errorType={ErrorType}). Later failures are not logged.")]
    private static partial void LogTelemetryFailed(ILogger logger, string? errorType);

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
/// Creates its value on first use and remembers it, a failed creation included. Cancellation and
/// fatal errors are not remembered, so they leave no type or value broken.
/// </summary>
internal sealed class Deferred<T>(Func<T> create)
    where T : class
{
    private T? value;
    private volatile bool created;

    internal T? Value
    {
        get
        {
            if (!created)
            {
                value = AiTelemetrySources.TryCreate(create);
                created = true;
            }

            return value;
        }
    }
}
