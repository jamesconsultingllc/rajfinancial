using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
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
    private const string WRITE_FAILURE_SECRET = "synthetic-write-failure-detail";
    private const int NOT_FOUND_EVENT_ID = 5001;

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
        bool expectRethrow = false,
        ISerializationFactory? factory = null,
        ILogger<ExceptionMiddleware>? logger = null,
        Func<FunctionContext, Task>? beforeThrow = null)
    {
        var middleware = new ExceptionMiddleware(
            logger ?? new Mock<ILogger<ExceptionMiddleware>>().Object, factory ?? CreateMemoryPackNegotiatingFactory());

        using var invocation = InvocationSource.StartActivity(INVOCATION_SPAN);
        invocation.Should().NotBeNull("the test listener samples the invocation source");

        var act = () => middleware.Invoke(context, async ctx =>
        {
            if (beforeThrow is not null)
                await beforeThrow(ctx);
            throw thrown;
        });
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

    private static NotFoundException AssetNotFound() => new("ASSET_NOT_FOUND", "Asset not found.");

    private static ISerializationFactory CreateFailingFactory(System.Exception failure)
    {
        var factory = new Mock<ISerializationFactory>();
        factory.Setup(f => f.SerializeAsync(It.IsAny<ApiErrorResponse>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
        return factory.Object;
    }

    /// <summary>
    /// The span is an error and carries <paramref name="writeFailure"/>'s type after the original
    /// exception's event, and none of its text.
    /// </summary>
    private static void AssertWriteFailureRecorded(Activity invocation, Type writeFailure)
    {
        invocation.Status.Should().Be(ActivityStatusCode.Error, "the client did not get the response chosen for it");
        invocation.Events.Should().HaveCount(2, "the original exception and the write failure are both recorded");
        var tag = invocation.Events.Last().Tags.Should().ContainSingle("message and stack trace are left out").Subject;
        tag.Key.Should().Be(MiddlewareTelemetry.ExceptionTypeTag);
        tag.Value.Should().Be(writeFailure.FullName);
        var text = invocation.Events.SelectMany(e => e.Tags).Concat(invocation.TagObjects)
            .Select(t => t.Value?.ToString()).Append(invocation.StatusDescription);
        text.Should().NotContain(t => t != null && t.Contains(WRITE_FAILURE_SECRET));
    }

    private static void AssertReported(Capture capture, int? expectedStatus)
    {
        var exception = capture.Exceptions.Should().ContainSingle("each exception is counted once").Subject;
        exception[MiddlewareTelemetry.ExceptionTypeTag].Should().Be(nameof(NotFoundException));
        exception.GetValueOrDefault(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be(expectedStatus);
        exception.ContainsKey(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be(expectedStatus.HasValue);
        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be(expectedStatus);
        capture.ExceptionSpan.GetTagItem(MiddlewareTelemetry.ExceptionTypeTag).Should().Be(nameof(NotFoundException));
        capture.Durations.Should().Be(1);
    }

    /// <summary>
    /// Write failures, among them types that are normally not an error on a span: a cancellation
    /// (an aborted connection) and a handled client exception.
    /// </summary>
    private static readonly Dictionary<string, System.Exception> WriteFailures = new()
    {
        [nameof(IOException)] = new IOException(WRITE_FAILURE_SECRET),
        [nameof(TaskCanceledException)] = new TaskCanceledException(WRITE_FAILURE_SECRET),
        [nameof(ValidationException)] = new ValidationException(WRITE_FAILURE_SECRET),
    };

    [Theory]
    [InlineData(nameof(IOException))]
    [InlineData(nameof(TaskCanceledException))]
    [InlineData(nameof(ValidationException))]
    public async Task Invoke_WhenErrorWriteFailsAndFallbackIsSent_ReportsThe500AndMarksInvocationSpanAsError(string failure)
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());
        var writeFailure = WriteFailures[failure];

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation => AssertWriteFailureRecorded(invocation, writeFailure.GetType()),
            factory: CreateFailingFactory(writeFailure));

        AssertReported(capture, expectedStatus: StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task Invoke_WhenErrorAndFallbackWritesFail_ReportsNoStatusAndMarksInvocationSpanAsError()
    {
        using var capture = new Capture();
        var (context, request, _) = CreateContext(CreateMemoryPackNegotiatingFactory());
        request!.Setup(r => r.CreateResponse()).Throws(new InvalidOperationException(WRITE_FAILURE_SECRET));

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation => AssertWriteFailureRecorded(invocation, typeof(InvalidOperationException)),
            expectRethrow: true);

        AssertReported(capture, expectedStatus: null);
    }

    [Fact]
    public async Task Invoke_WhenFunctionHadStartedTheResponse_ReportsItsStatusAndMarksInvocationSpanAsError()
    {
        using var capture = new Capture();
        var (httpContext, _) = KestrelLikeResponse.CreateHttpContext();
        var (context, _) = CreateAspNetCoreContext(httpContext);

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation =>
            {
                invocation.Status.Should().Be(ActivityStatusCode.Error, "the client got a truncated 202, not the 404");
                invocation.Events.Should().ContainSingle("no write was attempted, so only the original is recorded");
            },
            expectRethrow: true,
            beforeThrow: async _ =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status202Accepted;
                await httpContext.Response.Body.WriteAsync(new byte[] { 1 });
            });

        AssertReported(capture, expectedStatus: StatusCodes.Status202Accepted);
    }

    [Fact]
    public async Task Invoke_WhenErrorWriteFailsMidBody_ReportsTheStatusAlreadySentAndMarksInvocationSpanAsError()
    {
        using var capture = new Capture();
        var (httpContext, _) = KestrelLikeResponse.CreateHttpContext(KestrelLikeResponse.WriteFailure.MidBody);
        var (context, _) = CreateAspNetCoreContext(httpContext);

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation => AssertWriteFailureRecorded(invocation, typeof(IOException)),
            expectRethrow: true);

        AssertReported(capture, expectedStatus: StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task Invoke_WhenFallbackWriteFailsMidBody_ReportsThe500AlreadySentAndTheFirstWriteFailure()
    {
        using var capture = new Capture();
        var (httpContext, _) = KestrelLikeResponse.CreateHttpContext(KestrelLikeResponse.WriteFailure.MidBody);
        var (context, _) = CreateAspNetCoreContext(httpContext);

        // Serialization fails before any write, so the fallback's is the first to reach the body.
        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation => AssertWriteFailureRecorded(invocation, typeof(InvalidOperationException)),
            expectRethrow: true,
            factory: CreateFailingFactory(new InvalidOperationException(WRITE_FAILURE_SECRET)));

        AssertReported(capture, expectedStatus: StatusCodes.Status500InternalServerError);
    }

    /// <summary>The logger is the one collaborator whose failure escapes the publisher's own handling.</summary>
    [Theory]
    [InlineData(NOT_FOUND_EVENT_ID)]
    [InlineData(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID)]
    public async Task Invoke_WhenPublishingThrowsUnexpectedly_StillReportsTheExceptionOnce(int failingEventId)
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());
        var logger = CreateEnabledLogger();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(),
                It.Is<EventId>(e => e.Id == failingEventId),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<System.Exception?>(),
                It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()))
            .Throws(new IOException(WRITE_FAILURE_SECRET));

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation => AssertWriteFailureRecorded(invocation, typeof(IOException)),
            expectRethrow: true,
            factory: CreateFailingFactory(new InvalidOperationException(WRITE_FAILURE_SECRET)),
            logger: logger.Object);

        AssertReported(capture, expectedStatus: null);
    }

    [Fact]
    public async Task Invoke_WhenNonHttpInvocationThrowsAHandledException_LeavesInvocationSpanUnset()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory(), isHttp: false);

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation =>
            {
                invocation.Status.Should().Be(ActivityStatusCode.Unset, "no response was due, so none failed");
                invocation.Events.Should().ContainSingle();
            },
            expectRethrow: true);

        AssertReported(capture, expectedStatus: null);
    }

    [Fact]
    public async Task Invoke_WhenTheMappedResponseIsSent_ReportsItsStatusAndLeavesInvocationSpanUnset()
    {
        using var capture = new Capture();
        var (context, _, _) = CreateContext(CreateMemoryPackNegotiatingFactory());

        await InvokeUnderInvocationSpanAsync(
            context,
            AssetNotFound(),
            invocation =>
            {
                invocation.Status.Should().Be(ActivityStatusCode.Unset, "a 404 is a client outcome");
                invocation.Events.Should().ContainSingle(e => e.Name == EXCEPTION_EVENT);
            });

        AssertReported(capture, expectedStatus: StatusCodes.Status404NotFound);
    }
}
