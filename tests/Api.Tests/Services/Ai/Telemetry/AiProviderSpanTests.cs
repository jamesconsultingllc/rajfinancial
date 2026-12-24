using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Tests.Observability;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

/// <summary>
/// A provider's exception message can hold request content, so no provider span may carry it
/// (ADR 0003, AB#1215). The provider here is synthetic; nothing calls a network.
/// </summary>
public sealed class AiProviderSpanTests
{
    private const string Marker = "synthetic-provider-detail";
    private static readonly ActivitySource TestSource = new("RajFinancial.Api.Tests.ProviderSpans");
    private static readonly AiProviderOptions Options = new() { Model = "synthetic-model" };

    private static readonly string[] Descriptions =
    [
        "The AI provider call failed.",
        "The AI provider request failed.",
        "The AI provider call timed out.",
        "The AI provider call was canceled.",
    ];

    public enum Provider { Ollama, Foundry, Anthropic }

    public enum Failure { Call, BeforeStream, FirstMove, MidStream }

    public static TheoryData<Provider, Failure> Paths()
    {
        var data = new TheoryData<Provider, Failure>();
        foreach (var provider in Enum.GetValues<Provider>())
        {
            foreach (var failure in Enum.GetValues<Failure>())
                data.Add(provider, failure);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task Provider_failure_reaches_the_caller_but_not_the_span(Provider provider, Failure failure)
    {
        var thrown = new InvalidOperationException(Marker, new IOException(Marker));
        var client = Pipeline(provider, new ThrowingChatClient(thrown, failure));

        var (caught, spans) = await RunAsync(client, failure);

        caught.Should().BeSameAs(thrown, "callers classify the provider's own exception");
        caught!.StackTrace.Should().Contain(nameof(ThrowingChatClient));
        var span = spans.Should().ContainSingle().Which;
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.StatusDescription.Should().Be("The AI provider call failed.");
        AllText(span).Should().NotContain(Marker);
        span.GetTagItem("error.type").Should().Be("RajFinancial.Api.Services.Ai.Providers.AiProviderCallException");
        span.Events.Should().ContainSingle(e => e.Name == "exception").Which.Tags.Should()
            .ContainSingle(tag => tag.Key == "exception.type").Which.Value.Should().Be(typeof(InvalidOperationException).FullName);
    }

    public static TheoryData<Exception, string> Kinds() => new()
    {
        { new HttpRequestException(Marker), "The AI provider request failed." },
        { new TimeoutException(Marker), "The AI provider call timed out." },
        { new TaskCanceledException(Marker, new TimeoutException(Marker)), "The AI provider call timed out." },
        { new OperationCanceledException(Marker), "The AI provider call was canceled." },
        { new FormatException(Marker), "The AI provider call failed." },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_span_description_comes_from_a_closed_set(Exception thrown, string description)
    {
        var client = Pipeline(Provider.Anthropic, new ThrowingChatClient(thrown, Failure.Call));

        var (caught, spans) = await RunAsync(client, Failure.Call);

        caught.Should().BeSameAs(thrown);
        var span = spans.Should().ContainSingle().Which;
        span.StatusDescription.Should().Be(description).And.BeOneOf(Descriptions);
        AllText(span).Should().NotContain(Marker);
    }

    [Theory]
    [InlineData(Failure.Call)]
    [InlineData(Failure.MidStream)]
    public async Task Function_invocation_around_the_provider_adds_no_span_with_its_message(Failure failure)
    {
        var thrown = new InvalidOperationException(Marker);
        var tool = AIFunctionFactory.Create(() => "synthetic result", "synthetic_tool");
        var client = new ChatClientBuilder(Pipeline(Provider.Anthropic, new ThrowingChatClient(thrown, failure)))
            .UseFunctionInvocation()
            .Build();

        var (caught, spans) = await RunAsync(client, failure, new ChatOptions { Tools = [tool] });

        caught.Should().BeSameAs(thrown);
        spans.Should().NotBeEmpty();
        spans.Select(AllText).Should().OnlyContain(text => !text.Contains(Marker));
    }

    public static TheoryData<Provider, bool> Answers()
    {
        var data = new TheoryData<Provider, bool>();
        foreach (var provider in Enum.GetValues<Provider>())
        {
            data.Add(provider, false);
            data.Add(provider, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Provider_response_text_stays_off_spans_and_metrics(Provider provider, bool streaming)
    {
        var inner = new AnsweringChatClient(new ChatFinishReason(Marker));
        var client = Pipeline(provider, inner);
        var mine = new AsyncLocal<bool> { Value = true };
        var measured = new List<string>();
        using var meters = new MeterListener();
        meters.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == ObservabilityDomains.Ai && instrument.Name.StartsWith("gen_ai.", StringComparison.Ordinal))
                listener.EnableMeasurementEvents(instrument);
        };
        void Measure(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (!mine.Value) return;
            foreach (var tag in tags) measured.Add($"{tag.Key}={tag.Value}");
        }

        meters.SetMeasurementEventCallback<int>((_, _, tags, _) => Measure(tags));
        meters.SetMeasurementEventCallback<double>((_, _, tags, _) => Measure(tags));
        meters.Start();
        var request = new ChatOptions { StopSequences = [Marker], ConversationId = Marker, Temperature = 0.5f };
        ChatResponse? buffered = null;
        var updates = new List<ChatResponseUpdate>();

        var (caught, spans) = await RunAsync(async () =>
        {
            ChatMessage[] messages = [new(ChatRole.User, Marker)];
            if (!streaming)
            {
                buffered = await client.GetResponseAsync(messages, request);
                return;
            }

            await foreach (var update in client.GetStreamingResponseAsync(messages, request))
                updates.Add(update);
        });

        caught.Should().BeNull();
        if (streaming)
            updates.Should().Equal(inner.Updates, "the caller gets the provider's own updates");
        else
            buffered.Should().BeSameAs(inner.Response, "the caller gets the provider's own response");
        inner.Received!.StopSequences.Should().Equal(Marker);
        inner.Received.ConversationId.Should().Be(Marker);
        inner.Received.Temperature.Should().Be(0.5f);
        var span = spans.Should().ContainSingle().Which;
        AllText(span).Should().NotContain(Marker);
        span.GetTagItem("gen_ai.request.model").Should().Be(Options.Model);
        span.GetTagItem("gen_ai.response.model").Should().Be(Options.Model);
        span.GetTagItem("gen_ai.usage.input_tokens").Should().Be(3);
        AllText(span).Should().Contain("gen_ai.response.finish_reasons=").And.Contain("other");
        measured.Should().NotBeEmpty().And.OnlyContain(tag => !tag.Contains(Marker));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("length")]
    [InlineData("tool_calls")]
    [InlineData("content_filter")]
    public async Task Known_finish_reasons_stay_on_the_span(string reason)
    {
        var client = Pipeline(Provider.Ollama, new AnsweringChatClient(new ChatFinishReason(reason)));

        var (_, spans) = await RunAsync(() => client.GetResponseAsync("question"));

        AllText(spans.Should().ContainSingle().Which).Should().Contain(reason);
    }

    public enum StreamFault { Current, DisposeAfterLastUpdate, DisposeAfterFailure, DisposeAfterEarlyBreak }

    [Theory]
    [InlineData(StreamFault.Current)]
    [InlineData(StreamFault.DisposeAfterLastUpdate)]
    [InlineData(StreamFault.DisposeAfterFailure)]
    [InlineData(StreamFault.DisposeAfterEarlyBreak)]
    public async Task A_stream_that_fails_outside_MoveNext_keeps_its_message_off_the_span(StreamFault fault)
    {
        var first = new InvalidOperationException(Marker);
        var onDispose = new IOException(Marker);
        var client = Wrapper(new FaultyStreamChatClient(fault, first, onDispose));

        var (caught, spans) = await RunAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync("question"))
            {
                if (fault == StreamFault.DisposeAfterEarlyBreak) break;
            }
        });

        var expected = fault is StreamFault.Current or StreamFault.DisposeAfterFailure ? (Exception)first : onDispose;
        caught.Should().BeSameAs(expected);
        var span = spans.Should().ContainSingle().Which;
        span.Status.Should().Be(ActivityStatusCode.Error);
        AllText(span).Should().NotContain(Marker);
        span.Events.Should().ContainSingle(e => e.Name == "exception").Which.Tags.Should()
            .ContainSingle(tag => tag.Key == "exception.type").Which.Value.Should().Be(expected.GetType().FullName);
    }

    [Fact]
    public async Task The_failure_is_recorded_on_the_calls_own_span_not_an_ambient_one()
    {
        var client = Wrapper(new LeavesSpanOpenChatClient(new InvalidOperationException(Marker)));

        var (_, spans) = await RunAsync(() => client.GetResponseAsync("question"));

        var provider = spans.Should().ContainSingle(a => a.GetTagItem("gen_ai.operation.name") != null).Which;
        provider.Events.Should().ContainSingle(e => e.Name == "exception");
    }

    // The telemetry wrapper with nothing between it and the client, so a layer in between cannot
    // hide where a failure comes from.
    private static IChatClient Wrapper(IChatClient inner) =>
        new ChatClientBuilder(inner).UseProviderTelemetry(Options.Model).Build();

    private static IChatClient Pipeline(Provider provider, IChatClient inner) => provider switch
    {
        Provider.Ollama => OllamaChatClientProvider.BuildPipeline(inner, Options),
        Provider.Foundry => FoundryChatClientProvider.BuildPipeline(inner, Options),
        Provider.Anthropic => AnthropicChatClientProvider.BuildPipeline(inner, Options),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    private static Task<(Exception? Caught, List<Activity> Spans)> RunAsync(IChatClient client, Failure failure,
        ChatOptions? options = null)
    {
        ChatMessage[] messages = [new(ChatRole.User, "synthetic question")];
        return RunAsync(() => failure == Failure.Call
            ? client.GetResponseAsync(messages, options)
            : client.GetStreamingResponseAsync(messages, options).ToChatResponseAsync());
    }

    private static async Task<(Exception? Caught, List<Activity> Spans)> RunAsync(Func<Task> call)
    {
        var telemetry = new TelemetryTestScope();
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source == TestSource || source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (!telemetry.IsCurrent) return;
                lock (stopped) stopped.Add(activity);
            },
        };
        ActivitySource.AddActivityListener(listener);

        using var parent = TestSource.StartActivity("test")!;
        Exception? caught = null;
        try
        {
            await call();
        }
        catch (Exception exception)
        {
            caught = exception;
        }

        AllText(parent).Should().NotContain(Marker);
        lock (stopped)
        {
            return (caught, stopped.Where(a => a.Source != TestSource).ToList());
        }
    }

    private static string AllText(Activity span) => string.Join('\n',
        new[] { span.DisplayName, span.StatusDescription }
            .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(span.Events.SelectMany(e => e.Tags.Select(tag => $"{e.Name}:{tag.Key}={tag.Value}")))
            .Concat(span.Baggage.Select(item => $"{item.Key}={item.Value}")));

    private sealed class ThrowingChatClient(Exception error, Failure failure) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => Task.FromException<ChatResponse>(Thrown());

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            failure == Failure.BeforeStream ? throw Thrown() : Stream();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private async IAsyncEnumerable<ChatResponseUpdate> Stream()
        {
            await Task.Yield();
            if (failure == Failure.MidStream) yield return new ChatResponseUpdate(ChatRole.Assistant, "part");
            throw Thrown();
        }

        // Thrown here once, so the instance has a stack trace that names this fake.
        private Exception Thrown()
        {
            try
            {
                throw error;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }
    }

    private abstract class FakeChatClient : IChatClient
    {
        public virtual Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public virtual IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            // These fakes hold nothing to release.
        }
    }

    private sealed class AnsweringChatClient(ChatFinishReason reason) : FakeChatClient
    {
        public ChatOptions? Received { get; private set; }

        public ChatResponse Response { get; } = new(new ChatMessage(ChatRole.Assistant, Marker))
        {
            ResponseId = Marker,
            ModelId = Marker,
            ConversationId = Marker,
            FinishReason = reason,
            Usage = new UsageDetails { InputTokenCount = 3, OutputTokenCount = 4 },
            AdditionalProperties = new() { [Marker] = Marker },
        };

        public List<ChatResponseUpdate> Updates { get; } =
        [
            new(ChatRole.Assistant, Marker) { ResponseId = Marker, ModelId = Marker, ConversationId = Marker },
            new(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 3, OutputTokenCount = 4 })])
            {
                ResponseId = Marker, ModelId = Marker, FinishReason = reason,
                AdditionalProperties = new() { [Marker] = Marker },
            },
        ];

        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Received = options;
            return Task.FromResult(Response);
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Received = options;
            foreach (var update in Updates)
            {
                await Task.Yield();
                yield return update;
            }
        }
    }

    private sealed class LeavesSpanOpenChatClient(Exception error) : FakeChatClient
    {
        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            // An SDK that leaves its own span current when it fails.
            _ = TestSource.StartActivity("sdk");
            return Task.FromException<ChatResponse>(error);
        }
    }

    private sealed class FaultyStreamChatClient(StreamFault fault, Exception first, Exception onDispose)
        : FakeChatClient, IAsyncEnumerable<ChatResponseUpdate>, IAsyncEnumerator<ChatResponseUpdate>
    {
        private int moves;

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => this;

        public IAsyncEnumerator<ChatResponseUpdate> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            this;

        public ChatResponseUpdate Current => fault == StreamFault.Current
            ? throw first
            : new ChatResponseUpdate(ChatRole.Assistant, "part");

        public ValueTask<bool> MoveNextAsync()
        {
            if (++moves == 1) return ValueTask.FromResult(true);
            return fault == StreamFault.DisposeAfterFailure ? throw first : ValueTask.FromResult(false);
        }

        public ValueTask DisposeAsync() => fault == StreamFault.Current ? ValueTask.CompletedTask : throw onDispose;
    }
}
