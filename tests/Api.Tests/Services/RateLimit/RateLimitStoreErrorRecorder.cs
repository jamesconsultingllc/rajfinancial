using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Tests.Services.RateLimit;

/// <summary>
/// Records every measurement of the rate-limit store-error counter (its value and its
/// <c>ratelimit.failure_reason</c>, null when absent) emitted from the creating test's own async flow
/// only. Other tests emit the same counter concurrently from their own execution contexts, which do
/// not see this recorder's scope flag, so nothing is muted or serialized.
/// </summary>
internal sealed class RateLimitStoreErrorRecorder : IDisposable
{
    // The counter RateLimitTelemetry.RecordStoreError emits to (private there).
    private const string StoreErrorsInstrument = "ratelimit.store.errors.count";

    private readonly AsyncLocal<bool> inScope = new();
    private readonly ConcurrentQueue<(long Value, string? Reason)> measurements = new();
    private readonly MeterListener listener = new();

    public RateLimitStoreErrorRecorder()
    {
        // Set synchronously in the caller's execution context, so it flows into the store calls it awaits.
        inScope.Value = true;
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == RateLimitTelemetry.SourceName && instrument.Name == StoreErrorsInstrument)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (!inScope.Value)
            {
                return;
            }

            string? reason = null;
            foreach (var tag in tags)
            {
                if (tag.Key == RateLimitTelemetry.FailureReasonTag)
                {
                    reason = tag.Value as string;
                }
            }

            measurements.Enqueue((value, reason));
        });
        listener.Start();
    }

    /// <summary>The store-error measurements recorded so far, in emission order.</summary>
    public IReadOnlyList<(long Value, string? Reason)> Measurements => [.. measurements];

    public void Dispose() => listener.Dispose();
}
