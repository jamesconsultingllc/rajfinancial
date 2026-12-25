using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

/// <summary>
/// AB#1233: Microsoft.Extensions.AI starts, stops and records around every provider call. A
/// listener that throws there changes neither what the caller gets nor how often the provider is
/// called.
/// </summary>
[Collection(nameof(AiTelemetryListenerFailureCollection))]
public sealed class AiProviderListenerFailureTests
{
    private const string Marker = "synthetic listener failure";

    public enum Throws { OnSample, OnSpanStart, OnSpanStop, OnRecord }

    public static TheoryData<Throws, bool> Stages()
    {
        var data = new TheoryData<Throws, bool>();
        foreach (var where in Enum.GetValues<Throws>())
        {
            data.Add(where, false);
            data.Add(where, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task The_caller_gets_the_whole_answer_from_one_call(Throws where, bool streaming)
    {
        var provider = new FakeProvider();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var client = Client(provider, logger.Object);
        var options = new ChatOptions { ModelId = "requested" };
        var ambient = Activity.Current;
        using var hostile = new HostileListeners(where);

        if (streaming)
        {
            (await ReadAsync(client, options)).Should().Equal(provider.Updates);
            provider.Disposals.Should().Be(1);
        }
        else
        {
            (await client.GetResponseAsync("question", options)).Should().BeSameAs(provider.Response);
        }

        hostile.Calls.Should().BePositive("otherwise nothing was tested");
        provider.Calls.Should().Be(1);
        provider.Received.Should().BeSameAs(options);
        Activity.Current.Should().BeSameAs(ambient);
        var entry = logger.Invocations.Should().ContainSingle(i => i.Method.Name == nameof(ILogger.Log)).Which;
        entry.Arguments[2]!.ToString().Should().Contain(typeof(InvalidOperationException).FullName)
            .And.NotContain(Marker);
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task The_caller_gets_the_providers_own_exception_from_one_call(Throws where, bool streaming)
    {
        var failure = new IOException("synthetic provider failure");
        var provider = new FakeProvider { Failure = failure };
        var client = Client(provider);
        var received = new List<ChatResponseUpdate>();
        using var hostile = new HostileListeners(where);

        var call = async () =>
        {
            if (streaming)
                await ReadAsync(client, into: received);
            else
                await client.GetResponseAsync("question");
        };

        (await call.Should().ThrowAsync<IOException>()).Which.Should().BeSameAs(failure);
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
        provider.Calls.Should().Be(1);
        if (!streaming) return;
        received.Should().Equal(provider.Updates, "what came before the failure is still delivered");
        provider.Disposals.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task Broken_telemetry_does_not_let_a_provider_failures_text_out(Throws where, bool streaming)
    {
        const string providerText = "qzmk-synthetic-prompt-text";
        var failure = new IOException(providerText, new InvalidOperationException(providerText));
        var provider = new FakeProvider { Failure = failure };
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var client = Client(provider, logger.Object);
        var scope = new TelemetryTestScope();
        var spans = new ConcurrentQueue<Activity>();
        // Added before the hostile listeners, so it still sees the spans they fail on.
        using var recorder = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                scope.IsCurrent ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStarted = span => { if (scope.IsCurrent) spans.Enqueue(span); },
        };
        ActivitySource.AddActivityListener(recorder);
        using var hostile = new HostileListeners(where);

        var call = async () =>
        {
            if (streaming)
                await ReadAsync(client);
            else
                await client.GetResponseAsync("question");
        };

        (await call.Should().ThrowAsync<IOException>()).Which.Should().BeSameAs(failure);
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
        var logged = logger.Invocations.Where(i => i.Method.Name == nameof(ILogger.Log))
            .SelectMany(i => new[] { i.Arguments[2]?.ToString(), i.Arguments[3]?.ToString() });
        var traced = spans.SelectMany(span => span.TagObjects.Select(t => t.Value?.ToString())
            .Concat(span.Events.SelectMany(e => e.Tags).Select(t => t.Value?.ToString()))
            .Append(span.StatusDescription));
        logged.Concat(traced).Should().NotContain(text => text != null && text.Contains(providerText));
    }

    [Theory]
    [InlineData(Throws.OnSample)]
    [InlineData(Throws.OnSpanStart)]
    [InlineData(Throws.OnSpanStop)]
    [InlineData(Throws.OnRecord)]
    public async Task A_caller_that_stops_reading_closes_the_providers_stream(Throws where)
    {
        var provider = new FakeProvider();
        var client = Client(provider);
        using var hostile = new HostileListeners(where);

        await using (var updates = client.GetStreamingResponseAsync("question").GetAsyncEnumerator())
        {
            (await updates.MoveNextAsync()).Should().BeTrue();
            updates.Current.Should().BeSameAs(provider.Updates[0]);
        }

        hostile.Calls.Should().BePositive("otherwise nothing was tested");
        provider.Calls.Should().Be(1);
        provider.Disposals.Should().Be(1);
    }

    [Theory]
    [InlineData(Throws.OnSample)]
    [InlineData(Throws.OnSpanStart)]
    [InlineData(Throws.OnSpanStop)]
    [InlineData(Throws.OnRecord)]
    public async Task A_failure_to_close_the_providers_stream_still_reaches_the_caller(Throws where)
    {
        var failure = new IOException("synthetic close failure");
        var provider = new FakeProvider { CloseFailure = failure };
        var client = Client(provider);
        using var hostile = new HostileListeners(where);
        var updates = client.GetStreamingResponseAsync("question").GetAsyncEnumerator();
        await updates.MoveNextAsync();

        var close = () => updates.DisposeAsync().AsTask();

        (await close.Should().ThrowAsync<IOException>()).Which.Should().BeSameAs(failure);
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
        provider.Disposals.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task A_cancellation_thrown_by_a_listener_passes_through(Throws where, bool streaming)
    {
        var provider = new FakeProvider();
        var client = Client(provider);
        var canceled = new OperationCanceledException(Marker);
        using var hostile = new HostileListeners(where, canceled);

        var call = async () =>
        {
            if (streaming)
                await ReadAsync(client);
            else
                await client.GetResponseAsync("question");
        };

        (await call.Should().ThrowAsync<OperationCanceledException>()).Which.Should().BeSameAs(canceled);
        provider.Calls.Should().BeLessThanOrEqualTo(1);
        provider.Disposals.Should().Be(provider.Opened, "a stream that was opened is closed");
    }

    private static IChatClient Client(IChatClient provider, ILogger? logger = null) =>
        new ChatClientBuilder(provider).UseProviderTelemetry("synthetic-model", logger).Build();

    private static async Task<List<ChatResponseUpdate>> ReadAsync(
        IChatClient client, ChatOptions? options = null, List<ChatResponseUpdate>? into = null)
    {
        into ??= [];
        await foreach (var update in client.GetStreamingResponseAsync("question", options))
            into.Add(update);
        return into;
    }

    private sealed class FakeProvider : IChatClient
    {
        public Exception? Failure { get; init; }

        public Exception? CloseFailure { get; init; }

        public ChatResponse Response { get; } = new(new ChatMessage(ChatRole.Assistant, "answer"))
        {
            Usage = new UsageDetails { InputTokenCount = 3, OutputTokenCount = 4 },
        };

        public ChatResponseUpdate[] Updates { get; } =
        [
            new(ChatRole.Assistant, "one"),
            new(ChatRole.Assistant, "two"),
            new(ChatRole.Assistant,
                [new UsageContent(new UsageDetails { InputTokenCount = 3, OutputTokenCount = 4 })]),
        ];

        public int Calls { get; private set; }

        public int Opened { get; private set; }

        public int Disposals { get; private set; }

        public ChatOptions? Received { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Received = options;
            await Task.Yield();
            return Failure is null ? Response : throw Failure;
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Received = options;
            return StreamAsync(cancellationToken);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
            // Nothing to release.
        }

        private async IAsyncEnumerable<ChatResponseUpdate> StreamAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Opened++;
            try
            {
                foreach (var update in Updates)
                {
                    await Task.Yield();
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return update;
                }

                if (Failure is not null) throw Failure;
            }
            finally
            {
                Disposals++;
                if (CloseFailure is not null) throw CloseFailure;
            }
        }
    }

    // Attached after the client is built, so only what the library does per call reaches it.
    private sealed class HostileListeners : IDisposable
    {
        private readonly TelemetryTestScope telemetry = new();
        private readonly ActivityListener spans;
        private readonly MeterListener meters = new();
        private readonly Exception error;
        private int calls;

        public HostileListeners(Throws where, Exception? error = null)
        {
            this.error = error ?? new InvalidOperationException(Marker);
            spans = new ActivityListener
            {
                ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                {
                    if (where == Throws.OnSample) Fail();
                    return ActivitySamplingResult.AllDataAndRecorded;
                },
                ActivityStarted = _ => { if (where == Throws.OnSpanStart) Fail(); },
                ActivityStopped = _ => { if (where == Throws.OnSpanStop) Fail(); },
            };
            ActivitySource.AddActivityListener(spans);

            meters.InstrumentPublished = (instrument, listener) =>
            {
                if (where == Throws.OnRecord && instrument.Name.StartsWith("gen_ai.", StringComparison.Ordinal))
                    listener.EnableMeasurementEvents(instrument);
            };
            meters.SetMeasurementEventCallback<int>((_, _, _, _) => Fail());
            meters.SetMeasurementEventCallback<long>((_, _, _, _) => Fail());
            meters.SetMeasurementEventCallback<double>((_, _, _, _) => Fail());
            meters.Start();
        }

        public int Calls => Volatile.Read(ref calls);

        public void Dispose()
        {
            spans.Dispose();
            meters.Dispose();
        }

        private void Fail()
        {
            if (!telemetry.IsCurrent) return;
            Interlocked.Increment(ref calls);
            throw error;
        }
    }
}
