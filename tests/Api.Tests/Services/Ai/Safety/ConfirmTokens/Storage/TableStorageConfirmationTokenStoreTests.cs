using System.Diagnostics;
using Azure;
using Azure.Data.Tables;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens.Storage;

/// <summary>
/// PR-C-runtime: focused regression test mirroring the B1
/// <c>TableStorageRateLimitStoreTests</c> precedent. Asserts the
/// table-init failure path redacts the underlying
/// <see cref="RequestFailedException"/> message from the activity status
/// (which surfaces as the OTel <c>otel.status_description</c> tag) while
/// still routing the full exception through the structured logger so
/// operators retain full diagnostics. Broader behavioural coverage
/// (Issue/Claim/Complete/Abandon/CleanupExpired round-trips against
/// Azurite) is owned by the BDD integration tier in PR-D.
/// </summary>
public sealed class TableStorageConfirmationTokenStoreTests
{
    /// <summary>
    /// Marks the async flow of the capture in progress. Tests run in parallel and activity
    /// listeners are global, so a listener samples and keeps only the activities of its own flow.
    /// </summary>
    private static readonly AsyncLocal<object?> CurrentCapture = new();

    private const string PiiExceptionMessage = "Account=foo123;PartitionKey=user-AAA";
    private const string TableInitFailedReason = "table_init_failed";

    [Fact]
    public async Task IssueAsync_StoreInitFailure_RedactsActivityStatusButLogsException()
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

        var logger = new TestLogger<TableStorageConfirmationTokenStore>();
        var options = new AiOptions();
        options.Safety.Confirm.Storage.TableName = "AiConfirmTokens";

        var store = new TableStorageConfirmationTokenStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<AiOptions>(options),
            TimeProvider.System,
            logger);

        var activity = await CaptureIssueActivityAsync(async () =>
        {
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => store.IssueAsync(
                callerSubjectHash: "hash-AAA",
                toolScope: "test-scope",
                toolName: "test-tool",
                payloadHashSha256: new string('a', 64),
                entityId: null,
                ttl: TimeSpan.FromMinutes(5),
                ct: CancellationToken.None));
            thrown.InnerException.Should().BeSameAs(exception);
        });

        activity.Should().NotBeNull();
        activity!.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be(TableInitFailedReason);
        activity.StatusDescription.Should().NotContain("foo123");
        activity.StatusDescription.Should().NotContain("user-AAA");
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        logger.Exceptions.Should().ContainSingle(loggedException => ReferenceEquals(loggedException, exception));
    }

    [Fact]
    public async Task CleanupExpiredAsync_StoreInitFailure_SwallowsAndReturnsZero()
    {
        // R5-1 regression: GetClientAsync wraps init failures in
        // InvalidOperationException; CleanupExpiredAsync's catch must cover
        // that path so cleanup remains best-effort per IConfirmationTokenStore.
        var exception = new RequestFailedException(status: 500, message: PiiExceptionMessage);
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.CreateIfNotExistsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var tableServiceClient = new Mock<TableServiceClient>();
        tableServiceClient
            .Setup(c => c.GetTableClient(It.IsAny<string>()))
            .Returns(tableClient.Object);

        var logger = new TestLogger<TableStorageConfirmationTokenStore>();
        var options = new AiOptions();
        options.Safety.Confirm.Storage.TableName = "AiConfirmTokens";

        var store = new TableStorageConfirmationTokenStore(
            tableServiceClient.Object,
            new TestOptionsMonitor<AiOptions>(options),
            TimeProvider.System,
            logger);

        var deleted = await store.CleanupExpiredAsync(
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        deleted.Should().Be(0);
        logger.Exceptions.Should().Contain(loggedException => ReferenceEquals(loggedException, exception));
    }

    private static async Task<Activity?> CaptureIssueActivityAsync(Func<Task> action)
    {
        var marker = new object();
        CurrentCapture.Value = marker;
        Activity? captured = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ReferenceEquals(CurrentCapture.Value, marker)
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (ReferenceEquals(CurrentCapture.Value, marker))
                    captured = activity;
            },
        };
        ActivitySource.AddActivityListener(listener);

        using (AiSafetyTelemetry.ActivitySource!.StartActivity("Ai.Safety.IssueToken.Test"))
        {
            await action();
        }
        return captured;
    }

    private sealed class TestOptionsMonitor<TOptions>(TOptions currentValue) : IOptionsMonitor<TOptions>
    {
        public TOptions CurrentValue { get; } = currentValue;

        public TOptions Get(string? name) => CurrentValue;

        public IDisposable OnChange(Action<TOptions, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();

        public void Dispose() { }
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
