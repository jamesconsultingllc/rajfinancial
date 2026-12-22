using System.Diagnostics;
using FluentAssertions;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
/// Tests for <see cref="ActivityExceptionExtensions.RecordExceptionOutcome"/>: which exceptions reach
/// a span, and that the caller's token and redaction are independent of each other.
/// </summary>
public class ActivityExceptionExtensionsTests
{
    private const string EXCEPTION_EVENT = "exception";
    private const string MESSAGE_TAG = "exception.message";
    private const string STACK_TRACE_TAG = "exception.stacktrace";
    private const string FAKE_SECRET = "synthetic-request-content";

    private static readonly CancellationToken Live = new(canceled: false);
    private static readonly CancellationToken Cancelled = new(canceled: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordExceptionOutcome_WhenCallerTokenIsNotCancelled_RecordsATimeoutAsError(bool redactDetails)
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new TaskCanceledException("timed out"), redactDetails, callerToken: Live);

        activity.Status.Should().Be(ActivityStatusCode.Error, "the caller is still waiting, so this is a server failure");
        activity.Events.Should().ContainSingle(e => e.Name == EXCEPTION_EVENT);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordExceptionOutcome_WhenCallerTokenIsCancelled_RecordsNothing(bool redactDetails)
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new OperationCanceledException(), redactDetails, callerToken: Cancelled);

        activity.Status.Should().Be(ActivityStatusCode.Unset);
        activity.Events.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordExceptionOutcome_WithoutCallerToken_TreatsEveryCancellationAsTheCallers(bool redactDetails)
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(new TaskCanceledException("timed out"), redactDetails);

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
    public void RecordExceptionOutcome_WithRedaction_RecordsOnlyTheExceptionType()
    {
        using var activity = new Activity("test");
        var thrown = Throw(new InvalidOperationException(FAKE_SECRET, new IOException(FAKE_SECRET)));

        activity.RecordExceptionOutcome(thrown, redactDetails: true, callerToken: Live);

        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be(nameof(InvalidOperationException));
        activity.TagObjects.Should().BeEmpty();
        var tag = activity.Events.Should().ContainSingle().Which.Tags
            .Should().ContainSingle("the message and the stack trace are left out").Subject;
        tag.Key.Should().Be(MiddlewareTelemetry.ExceptionTypeTag);
        tag.Value.Should().Be(typeof(InvalidOperationException).FullName);
    }

    [Fact]
    public void RecordExceptionOutcome_WithoutRedaction_RecordsMessageAndStackTrace()
    {
        using var activity = new Activity("test");

        activity.RecordExceptionOutcome(Throw(new InvalidOperationException(FAKE_SECRET)), callerToken: Cancelled);

        var tags = activity.Events.Should().ContainSingle().Which.Tags.ToDictionary();
        tags[MESSAGE_TAG].Should().Be(FAKE_SECRET);
        tags[STACK_TRACE_TAG].Should().BeOfType<string>().Which.Should().Contain(nameof(Throw));
    }

    /// <summary>Throws and catches <paramref name="exception"/>, so it has a stack trace to redact.</summary>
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
