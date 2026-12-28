using System.Diagnostics.Metrics;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Observability;

public class TelemetryTestScopeTests
{
    [Fact]
    public async Task Listener_counts_its_own_measurements_and_not_those_of_another_flow()
    {
        using var meter = new Meter("RajFinancial.Api.Tests.TelemetryTestScope");
        var counter = meter.CreateCounter<long>("scope.test.count");
        var emitOther = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Started before the scope exists, as a test running in parallel would be.
        var other = Task.Run(async () =>
        {
            await emitOther.Task;
            counter.Add(100);
        });

        var scope = new TelemetryTestScope();
        var seen = new List<long>();
        using var listener = new MeterListener();
        listener.SetMeasurementEventCallback<long>((_, value, _, _) =>
        {
            if (scope.IsCurrent) seen.Add(value);
        });
        listener.EnableMeasurementEvents(counter);
        listener.Start();

        counter.Add(1);
        emitOther.SetResult();
        await other;
        await Task.Run(() => counter.Add(2));

        seen.Should().Equal(1, 2);
    }
}
