using System.Diagnostics;
using AwesomeAssertions;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
/// Tests for <see cref="ActivityExceptionExtensions.RecordExceptionOutcome"/>: which exceptions reach
/// a span, and what of them it gets.
/// </summary>
public class ActivityExceptionExtensionsTests
{
    private const string EXCEPTION_EVENT = "exception";
    private const string STACK_TRACE_TAG = "exception.stacktrace";
    private const string FAKE_SECRET = "synthetic-request-content";

    private static readonly CancellationToken Live = new(canceled: false);
    private static readonly CancellationToken Cancelled = new(canceled: true);

    [Fact]
    public void RecordExceptionOutcome_WhenCallerTokenIsNotCancelled_RecordsATimeoutAsError()
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new TaskCanceledException("timed out"), callerToken: Live);

        activity.Status.Should().Be(ActivityStatusCode.Error, "the caller is still waiting, so this is a server failure");
        activity.Events.Should().ContainSingle(e => e.Name == EXCEPTION_EVENT);
    }

    [Fact]
    public void RecordExceptionOutcome_WhenCallerTokenIsCancelled_RecordsNothing()
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new OperationCanceledException(), callerToken: Cancelled);

        activity.Status.Should().Be(ActivityStatusCode.Unset);
        activity.Events.Should().BeEmpty();
    }

    [Fact]
    public void RecordExceptionOutcome_WithoutCallerToken_TreatsEveryCancellationAsTheCallers()
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new TaskCanceledException("timed out"));

        activity.Status.Should().Be(ActivityStatusCode.Unset);
        activity.Events.Should().BeEmpty();
    }

    [Fact]
    public void RecordExceptionOutcome_WhenAnotherExceptionFollowsCancellation_StillRecordsIt()
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new IOException("disconnected"), callerToken: Cancelled);

        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.Events.Should().ContainSingle(e => e.Name == EXCEPTION_EVENT);
    }

    [Fact]
    public void RecordExceptionOutcome_RecordsTypeAndStackFramesButNotTheMessage()
    {
        using var activity = new Activity("test");
        var thrown = Throw(new InvalidOperationException(FAKE_SECRET, new IOException(FAKE_SECRET)));

        activity.RecordExceptionOutcome(thrown, callerToken: Live);

        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be(nameof(InvalidOperationException));
        activity.TagObjects.Should().BeEmpty();
        var tags = activity.Events.Should().ContainSingle().Which.Tags.ToDictionary();
        tags.Keys.Should().BeEquivalentTo(MiddlewareTelemetry.ExceptionTypeTag, "exception.message", STACK_TRACE_TAG);
        tags["exception.message"].Should().Be(typeof(InvalidOperationException).FullName);
        tags[MiddlewareTelemetry.ExceptionTypeTag].Should().Be(typeof(InvalidOperationException).FullName);
        tags[STACK_TRACE_TAG].Should().BeOfType<string>().Which.Should()
            .Contain(nameof(Throw)).And.Contain(typeof(IOException).FullName).And.NotContain(FAKE_SECRET);
    }

    /// <summary>Throws and catches <paramref name="exception"/>, so it has a stack trace to record.</summary>
    private static InvalidOperationException Throw(InvalidOperationException exception)
    {
        try
        {
            throw exception;
        }
        catch (InvalidOperationException caught)
        {
            return caught;
        }
    }
}
