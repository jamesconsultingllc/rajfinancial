using System.Diagnostics;
using Azure;
using Azure.Data.Tables;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.RateLimit.Storage;

public sealed class TableStorageRateLimitStoreTests
{
    private const string PiiExceptionMessage = "Account=foo123;PartitionKey=user-AAA";
    private const string TableInitFailedReason = "table_init_failed";
    private const string CleanupTableInitFailedReason = "cleanup_table_init_failed";

    [Fact]
    public async Task TryConsumeAsync_StoreFailure_RedactsActivityStatusButLogsException()
    {
        var exception = new RequestFailedException(status: 500, message: PiiExceptionMessage);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.CreateIfNotExistsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient
            .Setup(c => c.GetTableClient(It.IsAny<string>()))
            .Returns(tableClient.Object);

        var logger = new TestLogger<TableStorageRateLimitStore>();
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            logger,
            TimeProvider.System);
        var policy = new RateLimitPolicy(
            RateLimitPolicyKind.AiToolCalling,
            RequestsPerMinute: 1,
            RequestsPerHour: 1,
            RateLimitFailureMode.FailClosed);

        var activity = await CaptureStoreActivityAsync(() =>
            store.TryConsumeAsync("user-hash", policy, CancellationToken.None));

        activity.Should().NotBeNull();
        activity!.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be(TableInitFailedReason);
        activity.StatusDescription.Should().NotContain("foo123");
        activity.StatusDescription.Should().NotContain("user-AAA");
        activity.GetTagItem(RateLimitTelemetry.ErrorTypeTag).Should().Be(nameof(RequestFailedException));
        logger.Exceptions.Should().ContainSingle(loggedException => ReferenceEquals(loggedException, exception));
    }

    [Fact]
    public async Task TryConsumeAsync_RequireExistingProvisioning_SkipsCreateAndFailsClosedOnMissingTable()
    {
        var noEntity = new Mock<NullableResponse<RateLimitCounterEntity>>();
        noEntity.SetupGet(r => r.HasValue).Returns(false);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.GetEntityIfExistsAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(noEntity.Object);
        tableClient
            .Setup(c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(404, "The table specified does not exist.", "TableNotFound", null));

        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient
            .Setup(c => c.GetTableClient(It.IsAny<string>()))
            .Returns(tableClient.Object);

        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            TableProvisioning.RequireExisting);
        var policy = new RateLimitPolicy(
            RateLimitPolicyKind.AiToolCalling,
            RequestsPerMinute: 10,
            RequestsPerHour: 100,
            RateLimitFailureMode.FailClosed);

        var decision = await store.TryConsumeAsync("user-hash", policy, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.StoreUnavailable.Should().BeTrue();
        tableClient.Verify(c => c.CreateIfNotExistsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The minute and hour reads run in parallel. When one faults with a storage (or sanitized identity)
    // failure while the other observes the caller's cancellation, cancellation wins over the policy,
    // including a transient failure on the last attempt with no jitter delay to observe the token.
    [Theory]
    [InlineData(RateLimitFailureMode.FailOpen, true, 401)]
    [InlineData(RateLimitFailureMode.FailClosed, true, 401)]
    [InlineData(RateLimitFailureMode.FailOpen, false, 401)]
    [InlineData(RateLimitFailureMode.FailOpen, true, 503)]
    [InlineData(RateLimitFailureMode.FailClosed, false, 503)]
    public async Task TryConsumeAsync_storage_failure_beside_a_cancelled_read_reports_the_callers_cancellation(
        RateLimitFailureMode failureMode, bool requireExisting, int failureStatus)
    {
        using var caller = new CancellationTokenSource();
        var reads = 0;
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.GetEntityIfExistsAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string _, IEnumerable<string> _, CancellationToken token) =>
            {
                if (Interlocked.Increment(ref reads) == 1)
                {
                    caller.Cancel();
                    return Task.FromException<NullableResponse<RateLimitCounterEntity>>(
                        new RequestFailedException(failureStatus, "Synthetic storage failure."));
                }

                return Task.FromCanceled<NullableResponse<RateLimitCounterEntity>>(token);
            });
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions { RetryAttempts = 1, JitterMaxMs = 0 }),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            requireExisting ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing);
        var policy = new RateLimitPolicy(RateLimitPolicyKind.AiToolCalling, RequestsPerMinute: 10, RequestsPerHour: 100, failureMode);

        var act = () => store.TryConsumeAsync("user-hash", policy, caller.Token);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(caller.Token);
        reads.Should().Be(2);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public async Task CleanupExpiredAsync_query_failure_returns_zero_only_before_the_first_entity_in_RequireExisting_mode(
        bool requireExisting, bool failAfterFirstEntity, bool expectThrow)
    {
        var provisioning = requireExisting ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing;
        var failure = new RequestFailedException(403, "This request is not authorized.", "AuthorizationPermissionMismatch", null);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.QueryAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<RateLimitCounterEntity>.FromPages(CleanupPages(failAfterFirstEntity, failure)));
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            provisioning);

        using var errors = new RateLimitStoreErrorRecorder();
        var act = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        if (expectThrow)
            (await act.Should().ThrowAsync<RequestFailedException>()).Which.Should().BeSameAs(failure);
        else
            (await act()).Should().Be(0);
        IEnumerable<(long Value, string? Reason)> expected = expectThrow ? [] : [(1, CleanupTableInitFailedReason)];
        errors.Measurements.Should().Equal(expected);
    }

    // A storage failure that races the caller's cancellation on the keyless first query is the
    // caller's cancellation, not a zero-result cleanup.
    [Fact]
    public async Task CleanupExpiredAsync_keyless_first_query_failure_after_the_caller_cancelled_reports_cancellation()
    {
        using var caller = new CancellationTokenSource();
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.QueryAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<RateLimitCounterEntity>.FromPages(CancelThenFailPages(caller)));
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            TableProvisioning.RequireExisting);

        using var errors = new RateLimitStoreErrorRecorder();
        var act = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, caller.Token);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(caller.Token);
        errors.Measurements.Should().BeEmpty();
    }

    private static IEnumerable<Page<RateLimitCounterEntity>> CancelThenFailPages(CancellationTokenSource caller)
    {
        caller.Cancel();
        throw new RequestFailedException(503, "Synthetic storage failure.");
#pragma warning disable CS0162 // Unreachable: makes this an iterator, so the failure is raised during enumeration.
        yield break;
#pragma warning restore CS0162
    }

    private static IEnumerable<Page<RateLimitCounterEntity>> CleanupPages(bool failAfterFirstEntity, RequestFailedException failure)
    {
        if (failAfterFirstEntity)
        {
            yield return Page<RateLimitCounterEntity>.FromValues(
                [new RateLimitCounterEntity { PartitionKey = "user-hash", RowKey = "minute" }],
                continuationToken: "next",
                Mock.Of<Response>());
        }

        throw failure;
    }

    // Other tests emit spans with the same name concurrently, so only this call's own trace counts.
    private static async Task<Activity?> CaptureStoreActivityAsync(Func<Task<RateLimitDecision>> action)
    {
        using var parent = new Activity(nameof(TableStorageRateLimitStoreTests))
            .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            .Start();
        var traceId = parent.TraceId;
        Activity? captured = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RateLimitTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.TraceId == traceId
                ? ActivitySamplingResult.AllDataAndRecorded
                : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == RateLimitTelemetry.ActivityStoreTryConsume && activity.TraceId == traceId)
                    captured = activity;
            },
        };
        ActivitySource.AddActivityListener(listener);

        await action();
        return captured;
    }

    private sealed class TestOptionsMonitor<TOptions>(TOptions currentValue) : IOptionsMonitor<TOptions>
    {
        public TOptions CurrentValue { get; } = currentValue;

        public TOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
    }

    private sealed class TestLogger<T> : ILogger<T>
    {
        private readonly List<Exception> exceptions = [];

        public IReadOnlyList<Exception> Exceptions => exceptions;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
                exceptions.Add(exception);
        }
    }
}
