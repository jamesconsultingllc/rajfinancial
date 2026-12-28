using System.Diagnostics;
using System.Net;
using Azure;
using Azure.Data.Tables;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.Storage;

namespace RajFinancial.Api.Tests.Services.RateLimit.Storage;

public sealed class TableStorageRateLimitStoreTests
{
    private const string PiiExceptionMessage = "Account=foo123;PartitionKey=user-AAA";
    private const string TableInitFailedReason = "table_init_failed";
    private const string CLEANUP_TABLE_INIT_FAILED_REASON = TableStoreFailures.CleanupTableInitFailedReason;
    private const string CLEANUP_BATCH_FAILED_REASON = TableStoreFailures.CleanupBatchFailedReason;
    private const string USER_HASH = SyntheticStoreInputs.UserHash;
    private const string OTHER_USER_HASH = "other-user-hash";
    private const string MINUTE_ROW = "minute";
    private const string HOUR_ROW = "hour";
    private const string SYNTHETIC_FAILURE_MESSAGE = "Synthetic storage failure.";
    private const string RETRY_EXHAUSTED_REASON = TableStoreFailures.RetryExhaustedReason;
    private const string KEYLESS_TABLE = SyntheticTableNames.Initial;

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
            store.TryConsumeAsync(USER_HASH, policy, CancellationToken.None));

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
            .ThrowsAsync(new RequestFailedException(
                (int)HttpStatusCode.NotFound, TableStoreFailures.TableNotFoundMessage, TableStoreFailures.TableNotFoundErrorCode, null));

        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient
            .Setup(c => c.GetTableClient(It.IsAny<string>()))
            .Returns(tableClient.Object);

        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            TableProvisioning.RequireExisting,
            KEYLESS_TABLE);
        var policy = SyntheticRateLimitPolicies.FailClosed;

        var decision = await store.TryConsumeAsync(USER_HASH, policy, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.StoreUnavailable.Should().BeTrue();
        tableClient.Verify(c => c.CreateIfNotExistsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The minute and hour reads run in parallel. When one faults with a storage (or sanitized identity)
    // failure while the other observes the caller's cancellation, cancellation wins over the policy,
    // including a transient failure on the last attempt with no jitter delay to observe the token.
    [Theory]
    [InlineData(RateLimitFailureMode.FailOpen, true, (int)HttpStatusCode.Unauthorized)]
    [InlineData(RateLimitFailureMode.FailClosed, true, (int)HttpStatusCode.Unauthorized)]
    [InlineData(RateLimitFailureMode.FailOpen, false, (int)HttpStatusCode.Unauthorized)]
    [InlineData(RateLimitFailureMode.FailOpen, true, (int)HttpStatusCode.ServiceUnavailable)]
    [InlineData(RateLimitFailureMode.FailClosed, false, (int)HttpStatusCode.ServiceUnavailable)]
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
                        new RequestFailedException(failureStatus, SYNTHETIC_FAILURE_MESSAGE));
                }

                return Task.FromCanceled<NullableResponse<RateLimitCounterEntity>>(token);
            });
        var store = CreateSingleAttemptStore(tableClient, requireExisting);
        var policy = SyntheticRateLimitPolicies.For(failureMode);

        using var errors = new RateLimitStoreErrorRecorder();
        using var storeSpan = new StoreActivityCapture();
        var cancellation = caller.Token;
        var act = () => store.TryConsumeAsync(USER_HASH, policy, cancellation);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(caller.Token);
        reads.Should().Be(2);
        errors.Measurements.Should().BeEmpty("a cancelled request records no store error");
        storeSpan.Captured.Should().NotBeNull();
        storeSpan.Captured!.Status.Should().NotBe(ActivityStatusCode.Error, "a cancelled request sets no error status");
    }

    // The counter write (one transaction for both windows) follows the reads. When it fails after the
    // caller cancelled, cancellation wins over the policy: for a non-transient failure always, and for a
    // transient failure or a 409/412 conflict on the last attempt when no jitter delay is left to observe
    // the token.
    [Theory]
    [InlineData(RateLimitFailureMode.FailOpen, true, (int)HttpStatusCode.Forbidden)]
    [InlineData(RateLimitFailureMode.FailClosed, false, (int)HttpStatusCode.Forbidden)]
    [InlineData(RateLimitFailureMode.FailOpen, false, (int)HttpStatusCode.ServiceUnavailable)]
    [InlineData(RateLimitFailureMode.FailClosed, true, (int)HttpStatusCode.Conflict)]
    [InlineData(RateLimitFailureMode.FailOpen, true, (int)HttpStatusCode.PreconditionFailed)]
    public async Task TryConsumeAsync_counter_write_failure_after_the_caller_cancelled_reports_the_callers_cancellation(
        RateLimitFailureMode failureMode, bool requireExisting, int failureStatus)
    {
        using var caller = new CancellationTokenSource();
        var noEntity = new Mock<NullableResponse<RateLimitCounterEntity>>();
        noEntity.SetupGet(r => r.HasValue).Returns(false);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.GetEntityIfExistsAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(noEntity.Object);
        tableClient
            .Setup(c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                caller.Cancel();
                return Task.FromException<Response<IReadOnlyList<Response>>>(
                    new RequestFailedException(failureStatus, SYNTHETIC_FAILURE_MESSAGE));
            });
        var store = CreateSingleAttemptStore(tableClient, requireExisting);
        var policy = SyntheticRateLimitPolicies.For(failureMode);

        using var errors = new RateLimitStoreErrorRecorder();
        using var storeSpan = new StoreActivityCapture();
        var cancellation = caller.Token;
        var act = () => store.TryConsumeAsync(USER_HASH, policy, cancellation);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(caller.Token);
        tableClient.Verify(
            c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()),
            Times.Once);
        errors.Measurements.Should().BeEmpty("a cancelled request records no store error");
        storeSpan.Captured.Should().NotBeNull();
        storeSpan.Captured!.Status.Should().NotBe(ActivityStatusCode.Error, "a cancelled request sets no error status");
    }

    // Without cancellation, a last attempt that ends in a transient failure or a 409/412 conflict exhausts the retry
    // budget: the store reports itself unavailable and applies the policy's failure mode, recording one retry-exhausted
    // store error. The caller's token can be cancelled but is not, like a request's token in production.
    [Theory]
    [InlineData(RateLimitFailureMode.FailOpen, true, (int)HttpStatusCode.ServiceUnavailable)]
    [InlineData(RateLimitFailureMode.FailClosed, false, (int)HttpStatusCode.ServiceUnavailable)]
    [InlineData(RateLimitFailureMode.FailClosed, true, (int)HttpStatusCode.Conflict)]
    [InlineData(RateLimitFailureMode.FailOpen, false, (int)HttpStatusCode.PreconditionFailed)]
    public async Task TryConsumeAsync_last_attempt_failure_without_cancellation_applies_the_failure_mode(
        RateLimitFailureMode failureMode, bool requireExisting, int failureStatus)
    {
        using var caller = new CancellationTokenSource();
        var noEntity = new Mock<NullableResponse<RateLimitCounterEntity>>();
        noEntity.SetupGet(r => r.HasValue).Returns(false);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.GetEntityIfExistsAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(noEntity.Object);
        tableClient
            .Setup(c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(failureStatus, SYNTHETIC_FAILURE_MESSAGE));
        var store = CreateSingleAttemptStore(tableClient, requireExisting);
        var policy = SyntheticRateLimitPolicies.For(failureMode);

        using var errors = new RateLimitStoreErrorRecorder();
        var decision = await store.TryConsumeAsync(USER_HASH, policy, caller.Token);

        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        tableClient.Verify(
            c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()),
            Times.Once);
        IEnumerable<(long Value, string? Reason)> expected = [(1, RETRY_EXHAUSTED_REASON)];
        errors.Measurements.Should().Equal(expected);
    }

    // One attempt and no jitter delay, so the attempt's outcome ends the call.
    private static TableStorageRateLimitStore CreateSingleAttemptStore(Mock<TableClient> tableClient, bool requireExisting)
    {
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var provisioning = requireExisting ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing;
        return new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions
            {
                RetryAttempts = SyntheticRateLimitPolicies.SingleAttempt,
                JitterMaxMs = SyntheticRateLimitPolicies.NoJitterMs,
            }),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            provisioning,
            TableNameFor(provisioning));
    }

    // A keyless store (RequireExisting) is given its table name with its client; a connection-string store is given
    // none and reads it from its options at first use.
    private static string? TableNameFor(TableProvisioning provisioning) =>
        provisioning == TableProvisioning.RequireExisting ? KEYLESS_TABLE : null;

    [Theory]
    [InlineData(true, CleanupFailurePoint.FirstPage, false)]
    [InlineData(true, CleanupFailurePoint.AfterAnEmptyPage, true)]
    [InlineData(true, CleanupFailurePoint.AfterAnEntity, true)]
    [InlineData(false, CleanupFailurePoint.FirstPage, true)]
    public async Task CleanupExpiredAsync_query_failure_returns_zero_only_on_the_first_page_in_RequireExisting_mode(
        bool requireExisting, CleanupFailurePoint failurePoint, bool expectThrow)
    {
        var provisioning = requireExisting ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing;
        var failure = new RequestFailedException(
            (int)HttpStatusCode.Forbidden, SYNTHETIC_FAILURE_MESSAGE, TableStoreFailures.AuthorizationPermissionMismatchErrorCode, null);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.QueryAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<RateLimitCounterEntity>.FromPages(CleanupPages(failurePoint, failure)));
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            provisioning,
            TableNameFor(provisioning));

        using var errors = new RateLimitStoreErrorRecorder();
        var act = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        if (expectThrow)
            (await act.Should().ThrowAsync<RequestFailedException>()).Which.Should().BeSameAs(failure);
        else
            (await act()).Should().Be(0);
        IEnumerable<(long Value, string? Reason)> expected = expectThrow ? [] : [(1, CLEANUP_TABLE_INIT_FAILED_REASON)];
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
            TableProvisioning.RequireExisting,
            KEYLESS_TABLE);

        using var errors = new RateLimitStoreErrorRecorder();
        var cancellation = caller.Token;
        var act = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, cancellation);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(caller.Token);
        errors.Measurements.Should().BeEmpty();
    }

    // Cleanup is best effort per partition batch: a failed delete batch is dropped and counted once,
    // the next partition's batch still runs, and only the rows actually deleted are returned.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleanupExpiredAsync_failed_delete_batch_is_skipped_and_the_next_batch_still_runs(bool requireExisting)
    {
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.QueryAsync<RateLimitCounterEntity>(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<RateLimitCounterEntity>.FromPages(
            [
                Page<RateLimitCounterEntity>.FromValues(
                    [
                        new RateLimitCounterEntity { PartitionKey = USER_HASH, RowKey = MINUTE_ROW },
                        new RateLimitCounterEntity { PartitionKey = OTHER_USER_HASH, RowKey = MINUTE_ROW },
                        new RateLimitCounterEntity { PartitionKey = OTHER_USER_HASH, RowKey = HOUR_ROW },
                    ],
                    continuationToken: null,
                    Mock.Of<Response>()),
            ]));
        var failure = new RequestFailedException((int)HttpStatusCode.ServiceUnavailable, SYNTHETIC_FAILURE_MESSAGE);
        var submitted = new List<string[]>();
        tableClient
            .Setup(c => c.SubmitTransactionAsync(It.IsAny<IEnumerable<TableTransactionAction>>(), It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<TableTransactionAction> actions, CancellationToken _) =>
            {
                submitted.Add([.. actions.Select(action => action.Entity.PartitionKey)]);
                return submitted.Count == 1
                    ? Task.FromException<Response<IReadOnlyList<Response>>>(failure)
                    : Task.FromResult(Mock.Of<Response<IReadOnlyList<Response>>>());
            });
        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient.Setup(c => c.GetTableClient(It.IsAny<string>())).Returns(tableClient.Object);
        var provisioning = requireExisting ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing;
        var store = new TableStorageRateLimitStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<RateLimitOptions>(new RateLimitOptions()),
            new TestLogger<TableStorageRateLimitStore>(),
            TimeProvider.System,
            provisioning,
            TableNameFor(provisioning));

        using var errors = new RateLimitStoreErrorRecorder();
        var deleted = await store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        deleted.Should().Be(2);
        string[][] expectedBatches = [[USER_HASH], [OTHER_USER_HASH, OTHER_USER_HASH]];
        submitted.Should().BeEquivalentTo(expectedBatches, options => options.WithStrictOrdering());
        IEnumerable<(long Value, string? Reason)> expected = [(1, CLEANUP_BATCH_FAILED_REASON)];
        errors.Measurements.Should().Equal(expected);
    }

    // Deferred: the caller's token is cancelled and the failure raised only when the query enumerates its first page.
    private static IEnumerable<Page<RateLimitCounterEntity>> CancelThenFailPages(CancellationTokenSource caller) =>
        Enumerable.Repeat(caller, 1).Select(CancelThenFail);

    private static Page<RateLimitCounterEntity> CancelThenFail(CancellationTokenSource caller)
    {
        caller.Cancel();
        throw new RequestFailedException((int)HttpStatusCode.ServiceUnavailable, SYNTHETIC_FAILURE_MESSAGE);
    }

    // Where the cleanup query fails: on its first page, after a first page with no entities (Azure
    // Tables may return one with a continuation token), or after a first page with an entity.
    public enum CleanupFailurePoint
    {
        FirstPage,
        AfterAnEmptyPage,
        AfterAnEntity,
    }

    private static IEnumerable<Page<RateLimitCounterEntity>> CleanupPages(CleanupFailurePoint failurePoint, RequestFailedException failure)
    {
        if (failurePoint != CleanupFailurePoint.FirstPage)
        {
            RateLimitCounterEntity[] values = failurePoint == CleanupFailurePoint.AfterAnEntity
                ? [new RateLimitCounterEntity { PartitionKey = USER_HASH, RowKey = MINUTE_ROW }]
                : [];
            yield return Page<RateLimitCounterEntity>.FromValues(values, continuationToken: "next", Mock.Of<Response>());
        }

        throw failure;
    }

    private static async Task<Activity?> CaptureStoreActivityAsync(Func<Task<RateLimitDecision>> action)
    {
        using var storeSpan = new StoreActivityCapture();
        await action();
        return storeSpan.Captured;
    }

    // Captures the store span of calls made while it is alive. Other tests emit spans with the same name
    // concurrently, so only its own trace counts: its parent activity stays current for the caller.
    private sealed class StoreActivityCapture : IDisposable
    {
        private readonly Activity parent;
        private readonly ActivityListener listener;

        public StoreActivityCapture()
        {
            parent = new Activity(nameof(TableStorageRateLimitStoreTests))
                .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
                .Start();
            var traceId = parent.TraceId;
            listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == RateLimitTelemetry.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.TraceId == traceId
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None,
                ActivityStopped = activity =>
                {
                    if (activity.OperationName == RateLimitTelemetry.ActivityStoreTryConsume && activity.TraceId == traceId)
                        Captured = activity;
                },
            };
            ActivitySource.AddActivityListener(listener);
        }

        public Activity? Captured { get; private set; }

        public void Dispose()
        {
            listener.Dispose();
            parent.Dispose();
        }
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
