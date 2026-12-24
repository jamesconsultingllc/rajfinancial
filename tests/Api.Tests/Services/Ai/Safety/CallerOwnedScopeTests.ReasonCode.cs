using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;
using HttpResponseData = Microsoft.Azure.Functions.Worker.Http.HttpResponseData;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

public partial class CallerOwnedScopeTests
{
    [Fact]
    public async Task The_reason_code_reaches_neither_the_response_the_model_nor_a_span()
    {
        const string reason = AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument;
        var spans = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            // AuthenticationMiddlewareTests run with a bare context that a listener would make fail.
            ShouldListenTo = source => source.Name != AuthTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        var tool = WrapRead(new CallCounter());
        var services = Services(Principal(), HashOf(CallerA));

        // As a tool call of the model, through the loop that answers it.
        var provider = new OneCallClient(tool.Name, new Dictionary<string, object?> { ["input"] = "hi", ["ownerId"] = CallerB });
        using var loop = new FunctionInvokingChatClient(provider)
        {
            FunctionInvoker = (context, token) =>
            {
                context.Arguments.Services = services;
                return context.Function.InvokeAsync(context.Arguments, token);
            },
        };
        await loop.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], new ChatOptions { Tools = [tool] });

        // As the exception of a request, through the middleware's own mapping.
        var thrown = await ShouldRejectScope(() => tool.InvokeAsync(Args(services, ("ownerId", CallerB))).AsTask());
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);
        var middleware = new Api.Middleware.Exception.ExceptionMiddleware(
            Mock.Of<ILogger<Api.Middleware.Exception.ExceptionMiddleware>>(), factory);
        using (var requests = new ActivitySource("Tests.CallerOwnedRequest"))
        using (requests.StartActivity("request"))
        {
            // The middleware records the exception on the request's span.
            await middleware.Invoke(context, _ => throw thrown);
        }

        var body = ReadBodyText((HttpResponseData)invocationResult()!);

        thrown.ReasonCode.Should().Be(reason);
        body.Should().Contain(AiSafetyClientMessages.EntityScopeViolation).And.NotContain(reason);
        provider.Results.Should().ContainSingle().Which.Result?.ToString().Should().NotContain(reason);
        var recorded = spans.SelectMany(span => span.TagObjects
            .Concat(span.Events.SelectMany(e => e.Tags))
            .Select(tag => $"{tag.Key}={tag.Value}")
            .Append($"{span.DisplayName} {span.StatusDescription}")).ToList();
        spans.Should().Contain(span => span.DisplayName == "request" && span.Events.Any());
        recorded.Should().NotContain(text => text.Contains(reason));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ownerId")]
    [InlineData("Tool 'x' rejected: caller_not_authenticated.")]
    public void A_reason_code_outside_the_fixed_set_is_refused(string text)
    {
        var act = () => AiSafetyInvariantViolationException.ForCallerOwnedRejection(text);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>A model that asks for one tool call and then answers.</summary>
    private sealed class OneCallClient(string tool, Dictionary<string, object?> arguments) : IChatClient
    {
        private bool asked;

        public List<FunctionResultContent> Results { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (asked)
            {
                Results.AddRange(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "done")));
            }

            asked = true;
            return Task.FromResult(new ChatResponse(
                new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c1", tool, arguments)])));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
