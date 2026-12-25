using System.Diagnostics;
using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Tests.Observability;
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

    [Fact]
    public async Task A_refused_tool_call_counts_and_logs_its_reason()
    {
        var logger = new ReasonLogger<SafetyAIFunction>();
        using var counted = new RefusalCounts();
        var tool = Wrap(MakeEcho(new CallCounter()), logger);

        var ex = await ShouldRejectScope(() =>
            tool.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("ownerId", CallerB))).AsTask());

        ShouldHaveReported(AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument, ex, counted, logger.Reasons);
    }

    [Fact]
    public async Task A_confirm_refused_before_the_claim_counts_and_logs_its_reason()
    {
        var logger = new ReasonLogger<AiConfirmFunction>();
        using var counted = new RefusalCounts();
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        var confirm = BuildConfirm(store.Object, MakeEcho(new CallCounter(), ConfirmName), logger);

        var ex = await ShouldRejectScope(() => confirm.InvokeAsync(
            ConfirmArgs(Services(Principal(authenticated: false), HashOf(CallerA)), "tok")).AsTask());

        ShouldHaveReported(AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated, ex, counted, logger.Reasons);
    }

    [Fact]
    public async Task A_confirm_refused_after_the_claim_counts_and_logs_its_reason()
    {
        var logger = new ReasonLogger<AiConfirmFunction>();
        using var counted = new RefusalCounts();
        var store = new Mock<IConfirmationTokenStore>();
        store.Setup(s => s.ClaimAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(Entry(HashOf(CallerA), entityId: "ent-42")));
        var confirm = BuildConfirm(store.Object, MakeEcho(new CallCounter(), ConfirmName), logger);

        var ex = await ShouldRejectScope(() => confirm.InvokeAsync(
            ConfirmArgs(Services(Principal(), HashOf(CallerA)), "tok")).AsTask());

        ShouldHaveReported(AiSafetyTelemetry.ErrorTypeCallerOwnedEntityBound, ex, counted, logger.Reasons);
    }

    private static void ShouldHaveReported(
        string reason, AiSafetyInvariantViolationException thrown, RefusalCounts counted, IEnumerable<string?> logged)
    {
        thrown.ReasonCode.Should().Be(reason);
        logged.Should().Equal(reason);
        counted.ErrorTypes.Should().BeEquivalentTo(new[]
        {
            ("ai.safety.entity_scope_blocked.count", reason),
            ("ai.safety.bypass_attempt.count", reason),
        });
    }

    /// <summary>The <c>error.type</c> tag of every AI safety count that this test caused.</summary>
    private sealed class RefusalCounts : IDisposable
    {
        private readonly TelemetryTestScope scope = new();
        private readonly MeterListener listener = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<(string Counter, string? ErrorType)> counts = new();

        public RefusalCounts()
        {
            listener.InstrumentPublished = (instrument, self) =>
            {
                if (instrument.Meter.Name == ObservabilityDomains.Ai
                    && instrument.Name.StartsWith("ai.safety.", StringComparison.Ordinal))
                {
                    self.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
            {
                if (!scope.IsCurrent) return;
                string? errorType = null;
                foreach (var tag in tags)
                {
                    if (tag.Key == AiSafetyTelemetry.TagErrorType) errorType = tag.Value as string;
                }

                counts.Enqueue((instrument.Name, errorType));
            });
            listener.Start();
        }

        public IEnumerable<(string Counter, string? ErrorType)> ErrorTypes => counts;

        public void Dispose() => listener.Dispose();
    }

    /// <summary>Keeps the <c>Reason</c> value of every log entry that has one.</summary>
    private sealed class ReasonLogger<T> : ILogger<T>
    {
        private readonly List<string?> reasons = [];

        public IEnumerable<string?> Reasons => reasons;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
                reasons.AddRange(values.Where(value => value.Key == "Reason").Select(value => value.Value as string));
        }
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
