using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// What <see cref="ExceptionMiddleware"/> reports to OpenTelemetry: the outer invocation span's
/// status and exception event, its own <c>Middleware.Exception</c> span, and the exception and
/// duration metrics, on the paths where it rethrows as well as where it answers.
/// </summary>
public class ExceptionMiddlewareTelemetryTests
{
    private const string INVOCATION_SOURCE = "RajFinancial.Api.Tests.ExceptionMiddleware.Invocation";
    private const string INVOCATION_SPAN = "Invoke";
    private const string EXCEPTION_EVENT = "exception";
    private const string EXCEPTIONS_INSTRUMENT = "middleware.exceptions.count";
    private const string DURATION_INSTRUMENT = "middleware.duration.ms";
    private const string MIDDLEWARE_NAME = "ExceptionMiddleware";
    private const string OUTCOME_CANCELLED = "cancelled";

    private static readonly ActivitySource InvocationSource = new(INVOCATION_SOURCE);

    /// <summary>
    /// Marks the async flow of the running test, so measurements from other tests running in
    /// parallel are ignored.
    /// </summary>
    private static readonly AsyncLocal<object?> CurrentTest = new();

    /// <summary>The spans and measurements one middleware invocation produced.</summary>
    private sealed class Capture : IDisposable
    {
        private readonly object marker = new();
        private readonly ActivityListener activityListener;
        private readonly MeterListener meterListener;

        public Capture()
        {
            CurrentTest.Value = marker;
            activityListener = new ActivityListener
            {
                ShouldListenTo = source => source.Name is INVOCATION_SOURCE or MiddlewareTelemetry.SourceName,
                // Sample only this test's own activities: creating spans for tests running in
                // parallel would change their behaviour (activity?.SetTag(...) arguments would
                // start being evaluated).
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ReferenceEquals(CurrentTest.Value, marker)
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None,
                ActivityStopped = activity =>
                {
                    if (ReferenceEquals(CurrentTest.Value, marker))
                        MiddlewareSpans.Add(activity);
                },
            };
            ActivitySource.AddActivityListener(activityListener);

            meterListener = new MeterListener
            {
                InstrumentPublished = (instrument, listener) =>
                {
                    if (instrument.Meter.Name == MiddlewareTelemetry.SourceName)
                        listener.EnableMeasurementEvents(instrument);
                },
            };
            meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => Record(instrument, tags));
            meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => Record(instrument, tags));
            meterListener.Start();
        }

        public List<Activity> MiddlewareSpans { get; } = [];

        public List<Dictionary<string, object?>> Exceptions { get; } = [];

        public int Durations { get; private set; }

        private void Record(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (!ReferenceEquals(CurrentTest.Value, marker))
                return;

            var tagMap = new Dictionary<string, object?>();
            foreach (var tag in tags)
                tagMap[tag.Key] = tag.Value;
            if (!Equals(tagMap.GetValueOrDefault(MiddlewareTelemetry.MiddlewareTag), MIDDLEWARE_NAME))
                return;

            if (instrument.Name == EXCEPTIONS_INSTRUMENT)
                Exceptions.Add(tagMap);
            else if (instrument.Name == DURATION_INSTRUMENT)
                Durations++;
        }

        public Activity ExceptionSpan =>
            MiddlewareSpans.Should().ContainSingle(a => a.OperationName == MiddlewareTelemetry.ActivityException).Subject;

        public void Dispose()
        {
            activityListener.Dispose();
            meterListener.Dispose();
            CurrentTest.Value = null;
        }
    }

    private static async Task InvokeUnderInvocationSpanAsync(
        TestFunctionContext context,
        System.Exception thrown,
        Action<Activity> inspectInvocationSpan,
        bool expectRethrow = false)
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(new Mock<ILogger<ExceptionMiddleware>>().Object, factory);

        using var invocation = InvocationSource.StartActivity(INVOCATION_SPAN);
        invocation.Should().NotBeNull("the test listener samples the invocation source");

        var act = () => middleware.Invoke(context, _ => throw thrown);
        if (expectRethrow)
            await act.Should().ThrowAsync<System.Exception>();
        else
            await act.Should().NotThrowAsync();

        inspectInvocationSpan(invocation!);
    }

    [Fact]
    public async Task Invoke_WhenOperationCanceledWithoutInvocationCancellation_MarksInvocationSpanAsError()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());

        await InvokeUnderInvocationSpanAsync(
            context,
            new TaskCanceledException("HttpClient.Timeout elapsed"),
            invocation =>
            {
                invocation.Status.Should().Be(ActivityStatusCode.Error,
                    "a timeout answered with a 500 is a server failure, not a cancellation");
                invocation.Events.Should().ContainSingle(e => e.Name == EXCEPTION_EVENT);
            });
    }

    [Fact]
    public async Task Invoke_WhenInvocationCancelled_RecordsNothingOnInvocationSpanAndCountsCancelledOutcome()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        context.SetCancellationToken(cts.Token);

        await InvokeUnderInvocationSpanAsync(
            context,
            new OperationCanceledException(cts.Token),
            invocation =>
            {
                invocation.Status.Should().Be(ActivityStatusCode.Unset);
                invocation.Events.Should().BeEmpty();
            },
            expectRethrow: true);

        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.OutcomeTag).Should().Be(OUTCOME_CANCELLED);
        var counted = capture.Exceptions.Should().ContainSingle("cancellations are counted, and told apart by their outcome").Subject;
        counted[MiddlewareTelemetry.OutcomeTag].Should().Be(OUTCOME_CANCELLED);
        counted[MiddlewareTelemetry.ExceptionTypeTag].Should().Be(nameof(OperationCanceledException));
        counted.Should().NotContainKey(MiddlewareTelemetry.HttpStatusCodeTag, "no response is written for a cancelled invocation");
        capture.Durations.Should().Be(1);
    }

    [Fact]
    public async Task Invoke_WhenNonHttpInvocationThrows_RecordsExceptionWithoutHttpStatusAndDuration()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory(), isHttp: false);

        await InvokeUnderInvocationSpanAsync(
            context,
            new InvalidOperationException("queue handler failed"),
            invocation => invocation.Status.Should().Be(ActivityStatusCode.Error),
            expectRethrow: true);

        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag)
            .Should().BeNull("a queue or timer invocation has no HTTP status");
        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.ExceptionTypeTag)
            .Should().Be(nameof(InvalidOperationException));
        var exception = capture.Exceptions.Should().ContainSingle().Subject;
        exception.Should().NotContainKey(MiddlewareTelemetry.HttpStatusCodeTag);
        exception.Should().NotContainKey(MiddlewareTelemetry.OutcomeTag, "only cancellations carry an outcome");
        exception[MiddlewareTelemetry.ExceptionTypeTag].Should().Be(nameof(InvalidOperationException));
        capture.Durations.Should().Be(1);
    }

    [Fact]
    public async Task Invoke_WhenErrorAndFallbackWritesFail_RecordsExceptionAndDurationBeforeRethrowing()
    {
        using var capture = new Capture();
        var (context, request, _) = CreateContext(CreateMemoryPackNegotiatingFactory());
        request!.Setup(r => r.CreateResponse()).Throws(new InvalidOperationException("response unavailable"));

        await InvokeUnderInvocationSpanAsync(
            context,
            new NotFoundException("ASSET_NOT_FOUND", "Asset not found."),
            invocation => invocation.Status.Should().Be(ActivityStatusCode.Unset, "a 404 is a client outcome"),
            expectRethrow: true);

        var exception = capture.Exceptions.Should().ContainSingle().Subject;
        exception[MiddlewareTelemetry.HttpStatusCodeTag].Should().Be(404);
        capture.Durations.Should().Be(1);
    }

    [Fact]
    public async Task Invoke_WhenHttpInvocationThrows_TagsHttpStatusOnSpanAndMetric()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());

        await InvokeUnderInvocationSpanAsync(
            context,
            new NotFoundException("ASSET_NOT_FOUND", "Asset not found."),
            _ => { });

        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be(404);
        capture.Exceptions.Should().ContainSingle().Which[MiddlewareTelemetry.HttpStatusCodeTag].Should().Be(404);
        capture.Durations.Should().Be(1);
    }
}
