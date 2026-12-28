using System.Runtime.CompilerServices;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace RajFinancial.Api.Tests.Services.Ai.Spike;

/// <summary>
/// <b>Contract test</b> against <c>Microsoft.Extensions.AI</c>'s
/// <see cref="FunctionInvokingChatClient"/>. PR-A3 v5 design depends on a
/// specific behavior of M.E.AI 10.5: a custom <c>FunctionInvoker</c> hook that
/// (a) sets <c>ctx.Arguments.Services</c> to the request scope and (b) calls
/// <c>ctx.Function.InvokeAsync(ctx.Arguments, ct)</c> directly will result in
/// the tool seeing the request scope. Calling the previously-captured default
/// invoker substitutes a synthetic <see cref="IServiceProvider"/> and breaks
/// the channel.
/// </summary>
/// <remarks>
/// <b>If this test fails on a future M.E.AI upgrade,</b> our entire
/// <c>IAiRequestContextAccessor</c> tool-side propagation is broken. The
/// corresponding integration test
/// (<c>ChatClientFactoryFunctionInvokerTests</c>) will also fail, but this
/// contract test fails first and points the finger at the library, not at
/// our wiring. See plan.md "Decision (2026-05-06): Option A — keep both tests".
/// </remarks>
public sealed class MEAIFunctionInvokerContractTests
{
    [Fact]
    public async Task FunctionInvokerHook_PropagatesRequestScopeToTool()
    {
        using var root = new ServiceCollection().AddScoped<RequestMarker>().BuildServiceProvider();
        using var scope = root.CreateScope();
        var requestSp = scope.ServiceProvider;
        requestSp.GetRequiredService<RequestMarker>().Tag = "REQUEST-XYZ";

        var probe = new ProbeFunction();
        IChatClient inner = new ScriptedClient("probe");

        IChatClient client = new ChatClientBuilder(inner)
            .UseFunctionInvocation(loggerFactory: null, configure: fic =>
            {
                fic.FunctionInvoker = async (ctx, ct) =>
                {
                    ctx.Arguments.Services = requestSp;
                    return await ctx.Function.InvokeAsync(ctx.Arguments, ct);
                };
            })
            .Build();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { Tools = [probe] });

        probe.SeenServices.Should().BeSameAs(requestSp,
            "the FunctionInvoker hook MUST flow the request scope through to the tool. " +
            "If this fails, M.E.AI changed how AIFunctionArguments.Services is populated.");
        probe.ResolvedTag.Should().Be("REQUEST-XYZ",
            "the tool MUST be able to resolve scoped services through args.Services.");
    }

    private sealed class RequestMarker
    {
        public string Tag { get; set; } = "default";
    }

    private sealed class ProbeFunction : AIFunction
    {
        public IServiceProvider? SeenServices;
        public string? ResolvedTag;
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
            SeenServices = arguments.Services;
            ResolvedTag = arguments.Services?.GetService<RequestMarker>()?.Tag;
            return new ValueTask<object?>("ok");
        }
    }

    private sealed class ScriptedClient(string toolName) : IChatClient
    {
        private int _turn;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _turn++;
            if (_turn == 1)
            {
                var call = new FunctionCallContent("c1", toolName, new Dictionary<string, object?>());
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [call]))
                {
                    FinishReason = ChatFinishReason.ToolCalls,
                });
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "done"))
            {
                FinishReason = ChatFinishReason.Stop,
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate();
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
