using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

// The listeners here throw for every caller of the AI source and meter, so nothing runs beside them.
[CollectionDefinition(nameof(AiTelemetryListenerFailureCollection), DisableParallelization = true)]
public sealed class AiTelemetryListenerFailureCollection;

/// <summary>AB#1233: a telemetry listener that throws changes nothing about the request.</summary>
[Collection(nameof(AiTelemetryListenerFailureCollection))]
public sealed class AiTelemetryListenerFailureTests
{
    private const string CALLER = "test-caller-hash-32-chars-1234567";
    private const string TOKEN = "raw-token-abcdef";
    private const string TOOL = "synthetic.confirm";
    private const string PREVIEW = "preview.test";

    public enum Throws { OnRecord, OnSpanStart, OnSpanStop, OnSample }

    [Theory]
    [InlineData(Throws.OnRecord)]
    [InlineData(Throws.OnSpanStart)]
    [InlineData(Throws.OnSpanStop)]
    [InlineData(Throws.OnSample)]
    public async Task A_tool_keeps_its_result_and_its_exception(Throws where)
    {
        var failure = new InvalidOperationException("synthetic tool failure");
        var succeeds = Tool(AIFunctionFactory.Create(() => "synthetic result", "synthetic_tool"));
        var fails = Tool(AIFunctionFactory.Create(string () => throw failure, "synthetic_failure"));
        var ambient = Activity.Current;
        using var hostile = new HostileListeners(where);

        var result = await succeeds.InvokeAsync(new AIFunctionArguments());
        var call = () => fails.InvokeAsync(new AIFunctionArguments()).AsTask();

        result?.ToString().Should().Be("synthetic result");
        (await call.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(failure);
        Activity.Current.Should().BeSameAs(ambient);
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
    }

    [Fact]
    public async Task The_failure_is_reported_once_per_component_by_type()
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var tool = Tool(AIFunctionFactory.Create(() => "synthetic result", "synthetic_tool"), logger.Object);
        using var hostile = new HostileListeners(Throws.OnRecord);

        await tool.InvokeAsync(new AIFunctionArguments());
        await tool.InvokeAsync(new AIFunctionArguments());

        hostile.Calls.Should().Be(4, "two instruments, twice");
        var entry = logger.Invocations.Should().ContainSingle(i => i.Method.Name == nameof(ILogger.Log)).Which;
        entry.Arguments[2]!.ToString().Should().Contain(typeof(InvalidOperationException).FullName)
            .And.NotContain("synthetic listener failure");
        entry.Arguments[3].Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_log_sink_failure_is_swallowed_unless_it_holds_a_cancellation(bool cancellation)
    {
        Exception inner = cancellation ? new OperationCanceledException() : new IOException("synthetic");
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        logger.Setup(l => l.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Throws(new AggregateException(new AggregateException(inner)));

        var emit = () => AiTelemetrySources.Emit(logger.Object,
            () => throw new InvalidOperationException("synthetic listener failure"));

        if (cancellation)
            emit.Should().Throw<AggregateException>();
        else
            emit.Should().NotThrow();
    }

    [Theory]
    [InlineData(Throws.OnRecord)]
    [InlineData(Throws.OnSpanStart)]
    [InlineData(Throws.OnSpanStop)]
    public async Task Citation_validation_keeps_its_decision(Throws where)
    {
        var allowed = Citations("""{"question":"synthetic","answer":"No figures.","citations":[]}""");
        var rejected = Citations("""{"question":"synthetic","answer":"You have 42 accounts.","citations":[]}""");
        using var hostile = new HostileListeners(where);

        var response = await allowed.GetResponseAsync("synthetic question");
        var call = () => rejected.GetResponseAsync("synthetic question");
        var stream = () => rejected.GetStreamingResponseAsync("synthetic question");

        response.Text.Should().Contain("No figures.");
        await call.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        stream.Should().Throw<AiSafetyInvariantViolationException>();
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
    }

    [Theory]
    [InlineData(Throws.OnRecord)]
    [InlineData(Throws.OnSpanStart)]
    [InlineData(Throws.OnSpanStop)]
    public async Task A_confirmed_write_still_completes_its_token(Throws where)
    {
        var (confirm, store, args) = Confirmation(ConfirmTokenClaimResult.Granted(Entry(PREVIEW)));
        using var hostile = new HostileListeners(where);

        var result = await confirm.InvokeAsync(args);

        result?.ToString().Should().Be("written");
        store.Verify(s => s.CompleteAsync(TOKEN, CALLER, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(PREVIEW, "someone-else")]
    [InlineData("preview.someone_else", null)]
    public async Task A_refused_confirmation_still_rolls_its_token_back(string previewTool, string? entityId)
    {
        var (confirm, store, args) = Confirmation(ConfirmTokenClaimResult.Granted(Entry(previewTool, entityId)));
        using var hostile = new HostileListeners(Throws.OnRecord);

        var call = () => confirm.InvokeAsync(args).AsTask();

        await call.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        store.Verify(s => s.AbandonAsync(TOKEN, CALLER, It.IsAny<CancellationToken>()), Times.Once);
        hostile.Calls.Should().BePositive("otherwise nothing was tested");
    }

    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(OutOfMemoryException))]
    public void Cancellation_and_fatal_errors_pass_through_instrument_creation(Type thrown)
    {
        var error = (Exception)Activator.CreateInstance(thrown)!;

        var create = () => AiTelemetrySources.TryCreate<Counter<long>>("synthetic", () => throw error);

        create.Should().Throw<Exception>().Which.Should().BeSameAs(error);
    }

    private static AIFunction Tool(AIFunction inner, ILogger? logger = null) => new TelemetryAIFunction(
        inner,
        new DefaultAiTelemetryRedactor(Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('z', 32),
            HmacPrefixLength = 12,
        })),
        "synthetic.scope",
        logger);

    private static CitationValidatingChatClient Citations(string answer)
    {
        var inner = new Mock<IChatClient>();
        inner.Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));
        var monitor = Mock.Of<IOptionsMonitor<AiOptions>>(o => o.CurrentValue == new AiOptions
        {
            Safety = new AiSafetyOptions { CitationRetryBudget = 1 },
        });
        return new CitationValidatingChatClient(inner.Object, default, new AiRequestContextAccessor(),
            "synthetic-model", monitor, new AiProviderCapabilities(monitor),
            NullLogger<CitationValidatingChatClient>.Instance);
    }

    private static (AiConfirmFunction, Mock<IConfirmationTokenStore>, AIFunctionArguments) Confirmation(
        ConfirmTokenClaimResult claim)
    {
        var inner = AIFunctionFactory.Create((string input) => "written", name: TOOL);
        var store = new Mock<IConfirmationTokenStore>();
        store.Setup(s => s.ClaimAsync(TOKEN, CALLER, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(claim);
        var confirm = new AiConfirmFunction(
            inner,
            new AiToolDescriptor(AiToolScopes.Diagnostics, TOOL, _ => inner, AiToolKind.Confirm,
                EntityScopeRequirement.RequiresEntityClaim, ConfirmToolName: null, PreviewPayloadType: null),
            PREVIEW,
            store.Object,
            NullLogger<AiConfirmFunction>.Instance);

        var accessor = new AiRequestContextAccessor();
        var services = new ServiceCollection().AddSingleton<IAiRequestContextAccessor>(accessor)
            .BuildServiceProvider();
        accessor.Current = new AiRequestContext(new ClaimsPrincipal(new ClaimsIdentity("Test")), CALLER,
            RequestActivity: null, RequestScope: services);
        var domain = new AIFunctionArguments { ["input"] = "hi" };
        var args = new AIFunctionArguments
        {
            Services = services,
            [AiConfirmArgumentNames.ConfirmationToken] = TOKEN,
            [AiConfirmArgumentNames.PayloadHash] = ConfirmPayloadHashRecomputer.ComputeCanonicalHash(domain),
            ["input"] = "hi",
        };
        return (confirm, store, args);
    }

    private static ConfirmationTokenEntry Entry(string previewTool, string? entityId = null) => new()
    {
        TokenSha256 = "sha-of-token",
        CallerSubjectHash = CALLER,
        ToolScope = AiToolScopes.Diagnostics,
        ToolName = previewTool,
        PayloadHashSha256 = "unused",
        EntityId = entityId,
        State = ConfirmationTokenState.Issued,
        IssuedAt = DateTimeOffset.UtcNow.AddSeconds(-1),
        ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
    };

    private sealed class HostileListeners : IDisposable
    {
        private readonly ActivityListener spans;
        private readonly MeterListener meters = new();
        private int calls;

        public HostileListeners(Throws where)
        {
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
                if (where == Throws.OnRecord && instrument.Meter.Name == ObservabilityDomains.Ai)
                    listener.EnableMeasurementEvents(instrument);
            };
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
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("synthetic listener failure");
        }
    }
}
