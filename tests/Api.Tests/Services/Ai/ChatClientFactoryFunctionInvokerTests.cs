using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;
using Xunit;

namespace RajFinancial.Api.Tests.Services.Ai;

/// <summary>
/// PR-A3 v5 AC-spike integration test (plan.md §"Risk register / AC-spike").
/// Proves that <see cref="ChatClientFactory"/> wires the M.E.AI
/// <c>FunctionInvoker</c> hook correctly so a tool invoked through the
/// returned <see cref="IChatClient"/> sees the request-scoped
/// <see cref="IServiceProvider"/> set on <see cref="IAiRequestContextAccessor"/>.
///
/// If this test fails, PR-A1's tool-side principal resolution
/// (<c>SafetyAIFunction</c> → <c>arguments.Services.GetRequiredService&lt;IAiRequestContextAccessor&gt;()</c>)
/// is silently broken in production.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public sealed class ChatClientFactoryFunctionInvokerTests
{
    private static AiOptions Options() => new()
    {
        DefaultProvider = AiProviderId.Anthropic,
        Providers = new Dictionary<AiProviderId, AiProviderOptions>
        {
            [AiProviderId.Anthropic] = new()
            {
                Model = "claude-sonnet-4-5",
                ApiKeyEnvVar = "ANTHROPIC_API_KEY",
            },
        },
        ProviderCapabilities = new()
        {
            [AiProviderId.Anthropic] =
            [
                new() { Model = "claude-sonnet-4-5", StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
            ],
        },
    };

    private sealed class TestOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        // Match the no-op-disposable pattern established for this PR in
        // CitationValidatingChatClientTests / CitationValidatingChatClientRetryTests:
        // returning null from OnChange is signature-valid (IDisposable?) but
        // risks NRE if production code ever disposes the registration without
        // null-checking.
        public IDisposable OnChange(Action<AiOptions, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }

    private static IAiTelemetryRedactor Redactor() => new DefaultAiTelemetryRedactor(
        Microsoft.Extensions.Options.Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('p', 32),
            HmacPrefixLength = 12,
        }));

    [Fact]
    public async Task Tool_invocation_sees_request_scope_set_on_accessor()
    {
        var accessor = new AiRequestContextAccessor();
        using var rootSp = new ServiceCollection()
            .AddScoped<RequestMarker>()
            .BuildServiceProvider();
        using var scope = rootSp.CreateScope();
        scope.ServiceProvider.GetRequiredService<RequestMarker>().Tag = "REQUEST-XYZ";

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "user-1")], authenticationType: "test"));
        accessor.Current = new AiRequestContext(
            principal, "hash-1", RequestActivity: null, RequestScope: scope.ServiceProvider);

        var probe = new ProbeFunction();
        var scripted = new ScriptedToolCallClient("probe");
        var (factory, registry) = Factory(accessor, probe, scripted);

        var client = factory.GetClient();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] });

        probe.SeenServices.Should().BeSameAs(scope.ServiceProvider,
            "the FunctionInvoker hook MUST flow the accessor's RequestScope to args.Services");
        probe.ResolvedTag.Should().Be("REQUEST-XYZ",
            "the tool MUST resolve scoped services through args.Services");

        accessor.Current = null;
    }

    [Fact]
    public async Task A_model_that_keeps_calling_tools_is_stopped_after_a_few_rounds()
    {
        var accessor = new AiRequestContextAccessor();
        var probe = new ProbeFunction();
        var scripted = new ScriptedToolCallClient("probe", toolCallTurns: int.MaxValue);
        var (factory, registry) = Factory(accessor, probe, scripted);

        await factory.GetClient().GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] });

        ChatClientFactory.MAX_TOOL_ROUNDS_PER_REQUEST.Should().Be(5);
        probe.Invocations.Should().Be(ChatClientFactory.MAX_TOOL_ROUNDS_PER_REQUEST);
        scripted.Turns.Should().Be(ChatClientFactory.MAX_TOOL_ROUNDS_PER_REQUEST + 1);
    }

    [Fact]
    public async Task Calls_above_the_limit_of_one_round_are_answered_without_running_the_tool()
    {
        var accessor = new AiRequestContextAccessor();
        var probe = new ProbeFunction();
        var scripted = new ScriptedToolCallClient("probe", callsPerTurn: 6);
        var (factory, registry) = Factory(accessor, probe, scripted);

        await factory.GetClient().GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] });

        probe.Invocations.Should().Be(3);
        scripted.Results.Select(r => r.CallId).Should().Equal("c1-0", "c1-1", "c1-2", "c1-3", "c1-4", "c1-5");
        scripted.Results.Skip(3).Select(r => r.Result?.ToString()).Should().AllBe(
            "Not run: too many tool calls at once. Call at most 3 tools at a time.");
    }

    [Fact]
    public async Task The_limit_of_calls_applies_to_each_round_anew()
    {
        var accessor = new AiRequestContextAccessor();
        var probe = new ProbeFunction();
        var scripted = new ScriptedToolCallClient("probe", toolCallTurns: int.MaxValue, callsPerTurn: 6);
        var (factory, registry) = Factory(accessor, probe, scripted);

        await factory.GetClient().GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] });

        probe.Invocations.Should().Be(3 * ChatClientFactory.MAX_TOOL_ROUNDS_PER_REQUEST);
    }

    [Fact]
    public async Task Refused_calls_are_logged_once_for_each_round()
    {
        var logger = new RecordingLogger();
        var scripted = new ScriptedToolCallClient("probe", toolCallTurns: 2, callsPerTurn: 6);
        var (factory, registry) = Factory(new AiRequestContextAccessor(), new ProbeFunction(), scripted, logger);

        await factory.GetClient().GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] });

        logger.Events.Count(id => id == 8012).Should().Be(2);
        scripted.Results.Should().HaveCount(12, "every call gets an answer");
    }

    // The library answers an unknown name itself; the call still has its place among the others.
    [Fact]
    public async Task A_streamed_answer_keeps_the_limit_and_an_unknown_name_takes_a_position()
    {
        var probe = new ProbeFunction();
        var scripted = new ScriptedToolCallClient("probe", names: ["probe", "no_such_tool", "probe", "probe", "probe"]);
        var (factory, registry) = Factory(new AiRequestContextAccessor(), probe, scripted);

        // The whole pipeline refuses to stream, so this asks the configured tool loop inside it.
        var loop = factory.GetClient().GetService<FunctionInvokingChatClient>()!;
        await foreach (var _ in loop.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [.. registry.GetAll()] }))
        {
            // Reading the stream is what runs the rounds.
        }

        probe.Invocations.Should().Be(2);
        scripted.Results.Select(r => r.CallId).Should().Equal("c1-0", "c1-1", "c1-2", "c1-3", "c1-4");
        scripted.Results.Skip(3).Select(r => r.Result?.ToString()).Should().AllBe(
            "Not run: too many tool calls at once. Call at most 3 tools at a time.");
    }

    // The limit relies on this numbering, which the library's documentation does not spell out.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_library_numbers_the_calls_of_a_round_from_zero_in_the_order_asked(bool concurrent)
    {
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        var probe = new ProbeFunction();
        using var client = new FunctionInvokingChatClient(new ScriptedToolCallClient("probe", callsPerTurn: 6))
        {
            AllowConcurrentInvocation = concurrent,
            FunctionInvoker = (context, _) =>
            {
                seen[context.CallContent.CallId] = context.FunctionCallIndex;
                return ValueTask.FromResult<object?>("ok");
            },
        };

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], new ChatOptions { Tools = [probe] });

        seen.OrderBy(call => call.Key, StringComparer.Ordinal).Select(call => call.Value)
            .Should().Equal(0, 1, 2, 3, 4, 5);
    }

    private static (ChatClientFactory Factory, AiToolRegistry Registry) Factory(
        AiRequestContextAccessor accessor, AIFunction tool, IChatClient provider,
        ILogger<ChatClientFactory>? logger = null)
    {
        var descriptor = new AiToolDescriptor(
            AiToolScopes.Diagnostics,
            tool.Name,
            _ => tool,
            AiToolKind.Diagnostic,
            EntityScopeRequirement.None);
        var registry = new AiToolRegistry(
            [descriptor],
            new ServiceCollection().BuildServiceProvider(),
            Redactor(),
            NullLogger<SafetyAIFunction>.Instance,
            Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(),
            NullLogger<AiConfirmFunction>.Instance,
            NullLogger<AiToolRegistry>.Instance);

        var options = Options();
        var factory = new ChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(options),
            new TestOptionsMonitor(options),
            [new FakeChatClientProvider(AiProviderId.Anthropic, _ => provider)],
            registry,
            new AiProviderCapabilities(new TestOptionsMonitor(options)),
            accessor,
            NullLoggerFactory.Instance,
            logger ?? NullLogger<ChatClientFactory>.Instance);

        return (factory, registry);
    }

    private sealed class RecordingLogger : ILogger<ChatClientFactory>
    {
        public System.Collections.Concurrent.ConcurrentQueue<int> Events { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Events.Enqueue(eventId.Id);
    }

    private sealed class RequestMarker
    {
        public string Tag { get; set; } = "default";
    }

    private sealed class ProbeFunction : AIFunction
    {
        public IServiceProvider? SeenServices;
        public string? ResolvedTag;
        public int Invocations;
        public override string Name => "probe";
        private static readonly JsonElement CachedSchema = ParseSchema();
        private static JsonElement ParseSchema()
        {
            using var doc = JsonDocument.Parse("{\"type\":\"object\"}");
            return doc.RootElement.Clone();
        }
        public override JsonElement JsonSchema => CachedSchema;

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            Invocations++;
            SeenServices = arguments.Services;
            ResolvedTag = arguments.Services?.GetService<RequestMarker>()?.Tag;
            return new ValueTask<object?>("ok");
        }
    }

    private sealed class ScriptedToolCallClient(string toolName, int toolCallTurns = 1, int callsPerTurn = 1, string[]? names = null) : IChatClient
    {
        private int _turn;

        public int Turns => _turn;

        /// <summary>The tool results sent back to the model by its latest turn.</summary>
        public IReadOnlyList<FunctionResultContent> Results { get; private set; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _turn++;
            Results = [.. messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()];
            // Like a provider, it can call a tool only while it is offered one.
            if (_turn <= toolCallTurns && options?.Tools is { Count: > 0 })
            {
                var asked = names ?? [.. Enumerable.Repeat(toolName, callsPerTurn)];
                List<AIContent> calls = [.. asked.Select((name, i) =>
                    new FunctionCallContent($"c{_turn}-{i}", name, new Dictionary<string, object?>()))];
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, calls))
                {
                    FinishReason = ChatFinishReason.ToolCalls,
                });
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{\"answer\":\"ok\",\"question\":\"q\",\"citations\":[]}"))
            {
                FinishReason = ChatFinishReason.Stop,
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var update in response.ToChatResponseUpdates())
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
