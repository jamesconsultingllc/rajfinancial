using System.Diagnostics;
using Azure;
using Azure.Data.Tables;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;

namespace RajFinancial.Api.Tests.Services.RateLimit.Storage;

public sealed class TableStorageRateLimitStoreTests
{
    /// <summary>
    /// Marks the async flow of the capture in progress. Tests run in parallel and activity
    /// listeners are global, so a listener samples and keeps only the activities of its own flow.
    /// </summary>
    private static readonly AsyncLocal<object?> CurrentCapture = new();

    private const string PiiExceptionMessage = "Account=foo123;PartitionKey=user-AAA";
    private const string TableInitFailedReason = "table_init_failed";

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

    private static async Task<Activity?> CaptureStoreActivityAsync(Func<Task<RateLimitDecision>> action)
    {
        var marker = new object();
        CurrentCapture.Value = marker;
        Activity? captured = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RateLimitTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ReferenceEquals(CurrentCapture.Value, marker)
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (ReferenceEquals(CurrentCapture.Value, marker)
                    && activity.OperationName == RateLimitTelemetry.ActivityStoreTryConsume)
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
