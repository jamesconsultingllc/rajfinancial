using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Configuration;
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
        span.Events.Should().ContainSingle(e => e.Name == "exception").Which.Tags.Should().ContainSingle()
            .Which.Value.Should().Be(typeof(InvalidOperationException).FullName);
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

    private static IChatClient Pipeline(Provider provider, IChatClient inner) => provider switch
    {
        Provider.Ollama => OllamaChatClientProvider.BuildPipeline(inner, Options),
        Provider.Foundry => FoundryChatClientProvider.BuildPipeline(inner, Options),
        Provider.Anthropic => AnthropicChatClientProvider.BuildPipeline(inner, Options),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    private static async Task<(Exception? Caught, List<Activity> Spans)> RunAsync(IChatClient client, Failure failure,
        ChatOptions? options = null)
    {
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source == TestSource || source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (stopped) stopped.Add(activity);
            },
        };
        ActivitySource.AddActivityListener(listener);

        using var parent = TestSource.StartActivity("test")!;
        ChatMessage[] messages = [new(ChatRole.User, "synthetic question")];
        Exception? caught = null;
        try
        {
            if (failure == Failure.Call)
            {
                await client.GetResponseAsync(messages, options);
            }
            else
            {
                await client.GetStreamingResponseAsync(messages, options).ToChatResponseAsync();
            }
        }
        catch (Exception exception)
        {
            caught = exception;
        }

        AllText(parent).Should().NotContain(Marker);
        lock (stopped)
        {
            // Other tests emit on the same source in parallel; only this trace is this test's.
            return (caught, stopped.Where(a => a.TraceId == parent.TraceId && a.Source != TestSource).ToList());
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
}
