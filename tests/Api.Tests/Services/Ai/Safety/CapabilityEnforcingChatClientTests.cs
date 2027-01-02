using System.Diagnostics;
using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// Unit tests for <see cref="CapabilityEnforcingChatClient"/> (B2 AB#649 AC2).
/// Twelve cases from the rubber-ducked plan:
///   1.  Tools null → pass-through, no capability lookup
///   2.  Empty tools → pass-through
///   3.  Non-empty Tools + ChatToolMode.None → STILL rejected (defense-in-depth)
///   4.  SchemaBoundStructuredOutput + tools → pass-through
///   5.  JsonModeWithValidationRetry + tools → pass-through
///   6.  UnavailableForToolCalling + tools → throws + both counters + EventId 8102
///   7.  Streaming variant throws SYNCHRONOUSLY before IAsyncEnumerable materializes
///   8.  IAiProviderCapabilities throws → bubbles (fail loud)
///   9.  options.ModelId == null → uses configuredDefaultModel fallback
///   10. Composition-order test through real ChatClientBuilder pipeline
///   11. Ctor guard [Theory] for null/empty/whitespace configuredDefaultModel
///   12. DI smoke test through AddRajFinancialAi(...)
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class CapabilityEnforcingChatClientTests
{
    // ---- Test doubles ----

    /// <summary>Records every call so composition + bypass behavior is verifiable.</summary>
    private sealed class RecordingChatClient : IChatClient
    {
        public int GetResponseCallCount { get; private set; }
        public int GetStreamingCallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            GetResponseCallCount++;
            return Task.FromResult(new ChatResponse());
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            GetStreamingCallCount++;
            return Empty();

            static async IAsyncEnumerable<ChatResponseUpdate> Empty()
            {
                await Task.CompletedTask;
                yield break;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubCapabilities : IAiProviderCapabilities
    {
        private readonly Func<AiProviderId, string, AiStructuredOutputMode> _resolve;
        public int LookupCount { get; private set; }
        public string? LastModel { get; private set; }

        public StubCapabilities(AiStructuredOutputMode mode)
            : this((_, _) => mode) { }

        public StubCapabilities(Func<AiProviderId, string, AiStructuredOutputMode> resolve)
        {
            _resolve = resolve;
        }

        public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model)
        {
            LookupCount++;
            LastModel = model;
            return _resolve(provider, model);
        }
    }

    private sealed class ThrowingCapabilities : IAiProviderCapabilities
    {
        public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model) =>
            throw new InvalidOperationException("config gap");
    }

    /// <summary>
    /// Captures counter emissions on the shared <c>RajFinancial.Api.Ai</c> meter so
    /// Test #6 can assert that BOTH <c>ProviderCapabilityRejected</c> and
    /// <c>BypassAttempt</c> fire with the expected tags. Mirrors the listener in
    /// <c>TelemetryAIFunctionTests</c> — kept local to avoid cross-file test coupling.
    /// </summary>
    private sealed class CapturingMeterListener : IDisposable
    {
        private readonly MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        public List<(string Name, long Value, KeyValuePair<string, object?>[] Tags)> Counters { get; } = [];

        public CapturingMeterListener()
        {
            _listener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == "RajFinancial.Api.Ai")
                    {
                        l.EnableMeasurementEvents(instrument);
                    }
                },
            };
            _listener.SetMeasurementEventCallback<long>((inst, val, tags, _) =>
            {
                if (_scope.IsCurrent)
                    Counters.Add((inst.Name, val, tags.ToArray()));
            });
            _listener.Start();
        }

        public void Dispose() => _listener.Dispose();
    }

    /// <summary>
    /// Captures every log entry so Test #6 can assert EventId 8102
    /// (<c>ProviderCapabilityRejection</c>) is emitted by the decorator.
    /// </summary>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, eventId, formatter(state, exception)));
        }
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "RajFinancial.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private static CapabilityEnforcingChatClient Decorator(
        IChatClient inner,
        IAiProviderCapabilities capabilities,
        string defaultModel = "claude-sonnet-4-5",
        ILogger<CapabilityEnforcingChatClient>? logger = null) =>
        new(
            inner,
            AiProviderId.Anthropic,
            capabilities,
            defaultModel,
            logger ?? NullLogger<CapabilityEnforcingChatClient>.Instance);

    private static AIFunction Tool() =>
        AIFunctionFactory.Create(() => "ok", name: "test_tool");

    private static ChatOptions OptionsWithTools(ChatToolMode? mode = null, string? modelId = null) =>
        new()
        {
            Tools = [Tool()],
            ToolMode = mode,
            ModelId = modelId,
        };

    // ---- Case 1: Tools null → pass-through ----

    [Fact]
    public async Task GetResponseAsync_with_null_tools_passes_through_without_capability_lookup()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var sut = Decorator(inner, caps);

        await sut.GetResponseAsync([], options: null);

        inner.GetResponseCallCount.Should().Be(1);
        caps.LookupCount.Should().Be(0);
    }

    // ---- Case 2: Empty tools → pass-through ----

    [Fact]
    public async Task GetResponseAsync_with_empty_tools_passes_through_without_capability_lookup()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var sut = Decorator(inner, caps);
        var options = new ChatOptions { Tools = [] };

        await sut.GetResponseAsync([], options);

        inner.GetResponseCallCount.Should().Be(1);
        caps.LookupCount.Should().Be(0);
    }

    // ---- Case 3: Tools + ChatToolMode.None → STILL rejected ----

    [Fact]
    public async Task GetResponseAsync_rejects_when_tools_present_even_with_ChatToolMode_None()
    {
        // Defense-in-depth: gate on Tools.Count > 0 alone — caller can flip ToolMode
        // at runtime; we don't trust it.
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var sut = Decorator(inner, caps);
        var options = OptionsWithTools(mode: ChatToolMode.None);

        var act = async () => await sut.GetResponseAsync([], options);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.GetResponseCallCount.Should().Be(0);
    }

    // ---- Case 4: SchemaBoundStructuredOutput + tools → pass-through ----

    [Fact]
    public async Task GetResponseAsync_passes_through_when_mode_is_SchemaBoundStructuredOutput()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.SchemaBoundStructuredOutput);
        var sut = Decorator(inner, caps);

        await sut.GetResponseAsync([], OptionsWithTools());

        inner.GetResponseCallCount.Should().Be(1);
    }

    // ---- Case 5: JsonModeWithValidationRetry + tools → pass-through ----

    [Fact]
    public async Task GetResponseAsync_passes_through_when_mode_is_JsonModeWithValidationRetry()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.JsonModeWithValidationRetry);
        var sut = Decorator(inner, caps);

        await sut.GetResponseAsync([], OptionsWithTools());

        inner.GetResponseCallCount.Should().Be(1);
    }

    // ---- Case 6: UnavailableForToolCalling + tools → throws + both counters ----

    [Fact]
    public async Task GetResponseAsync_throws_and_emits_both_counters_on_UnavailableForToolCalling()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var capturedLogger = new CapturingLogger<CapabilityEnforcingChatClient>();
        using var meterListener = new CapturingMeterListener();

        var sut = Decorator(inner, caps, logger: capturedLogger);

        var act = async () => await sut.GetResponseAsync([], OptionsWithTools());

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.ProviderLacksStructuredOutput);
        inner.GetResponseCallCount.Should().Be(0);

        // The 422 body carries the message: no provider, model or capability-mode names (SEC-001).
        ex.Which.Message.Should().Be(AiSafetyClientMessages.ProviderLacksStructuredOutput);
        ex.Which.Message.Should().NotContain(nameof(AiProviderId.Anthropic))
            .And.NotContain("claude-sonnet")
            .And.NotContain(nameof(AiStructuredOutputMode.UnavailableForToolCalling));

        // BOTH counters fire on rejection: ProviderCapabilityRejected (AC2 dashboard)
        // + BypassAttempt (AC8 catch-all). Names sourced from AiSafetyTelemetry.
        var rejectedCounter = AiSafetyTelemetry.ProviderCapabilityRejected!.Name;
        var bypassCounter = AiSafetyTelemetry.BypassAttempt!.Name;

        // Filter by decorator-specific tags. BypassAttempt is also fired by
        // SafetyAIFunction in parallel test classes; isolate by the
        // provider_capability invariant tag value which only the decorator emits.
        meterListener.Counters.Should().ContainSingle(c =>
                c.Name == rejectedCounter
                && c.Value == 1
                && c.Tags.Any(t => t.Key == AiSafetyTelemetry.TagCapabilityMode))
            .Which.Tags.Should().Contain(t => t.Key == AiSafetyTelemetry.TagProviderKey);

        meterListener.Counters.Should().ContainSingle(c =>
                c.Name == bypassCounter
                && c.Value == 1
                && c.Tags.Any(t =>
                    t.Key == AiSafetyTelemetry.TagSafetyInvariant
                    && (t.Value as string) == AiSafetyTelemetry.InvariantProviderCapability));

        // EventId 8102 (ProviderCapabilityRejection) emitted.
        capturedLogger.Entries.Should().Contain(e => e.EventId.Id == 8102);
    }

    // ---- Case 6b: dedicated Ai.Safety.CapabilityCheck activity is started ----
    // Round-5 reviewer fix: PR-A2 plan §Telemetry promises an activity per gate
    // call; before this test was added, code only tagged Activity.Current
    // (which can be null when invoked outside an HTTP scope, e.g., from a
    // background timer), so traces silently lost the gate decision.

    [Fact]
    public async Task GetResponseAsync_starts_CapabilityCheck_activity_on_reject_and_allow()
    {
        var captured = new List<Activity>();
        var scope = new TelemetryTestScope();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "RajFinancial.Api.Ai",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                scope.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (scope.IsCurrent && activity.OperationName == AiSafetyTelemetry.SpanCapabilityCheck)
                {
                    captured.Add(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);

        // Reject path
        var rejectInner = new RecordingChatClient();
        var rejectCaps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var rejectSut = Decorator(rejectInner, rejectCaps);
        await rejectSut
            .Invoking(s => s.GetResponseAsync([], OptionsWithTools()))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>();

        // Allow path
        var allowInner = new RecordingChatClient();
        var allowCaps = new StubCapabilities(AiStructuredOutputMode.SchemaBoundStructuredOutput);
        var allowSut = Decorator(allowInner, allowCaps);
        await allowSut.GetResponseAsync([], OptionsWithTools());

        captured.Should().HaveCount(2, "one activity per gate call (reject + allow)");

        var rejectActivity = captured[0];
        rejectActivity.GetTagItem(AiSafetyTelemetry.TagOutcome).Should().Be(AiSafetyTelemetry.OutcomeReject);
        rejectActivity.GetTagItem(AiSafetyTelemetry.TagProviderKey).Should().NotBeNull();
        rejectActivity.GetTagItem(AiSafetyTelemetry.TagCapabilityMode)
            .Should().Be(nameof(AiStructuredOutputMode.UnavailableForToolCalling));

        var allowActivity = captured[1];
        allowActivity.GetTagItem(AiSafetyTelemetry.TagOutcome).Should().Be(AiSafetyTelemetry.OutcomeAllow);
        allowActivity.GetTagItem(AiSafetyTelemetry.TagCapabilityMode)
            .Should().Be(nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput));
    }

    // ---- Case 7: Streaming throws SYNCHRONOUSLY before IAsyncEnumerable materializes ----

    [Fact]
    public void GetStreamingResponseAsync_throws_synchronously_before_enumerator_materializes()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);
        var sut = Decorator(inner, caps);

        // Critical: invoke the method itself (no await, no MoveNextAsync).
        // An async iterator implementation would defer the throw to the first
        // MoveNextAsync(); we use a sync wrapper so the exception surfaces here.
        Action invoke = () => sut.GetStreamingResponseAsync([], OptionsWithTools());

        invoke.Should().Throw<AiSafetyInvariantViolationException>();
        inner.GetStreamingCallCount.Should().Be(0);
    }

    // ---- Case 8: IAiProviderCapabilities throws → bubble ----

    [Fact]
    public async Task GetResponseAsync_bubbles_capability_lookup_exception()
    {
        // Fail loud — config gap should NOT be silently allowed through.
        var inner = new RecordingChatClient();
        var sut = Decorator(inner, new ThrowingCapabilities());

        var act = async () => await sut.GetResponseAsync([], OptionsWithTools());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("config gap");
        inner.GetResponseCallCount.Should().Be(0);
    }

    // ---- Case 9: ModelId null → uses configuredDefaultModel ----

    [Fact]
    public async Task GetResponseAsync_uses_configured_default_model_when_options_ModelId_is_null()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.SchemaBoundStructuredOutput);
        var sut = Decorator(inner, caps, defaultModel: "claude-sonnet-4-5");

        // ModelId intentionally null on the options — provider adapters often defer it.
        await sut.GetResponseAsync([], OptionsWithTools(modelId: null));

        caps.LastModel.Should().Be("claude-sonnet-4-5");
    }

    [Fact]
    public async Task GetResponseAsync_prefers_options_ModelId_over_configured_default()
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.SchemaBoundStructuredOutput);
        var sut = Decorator(inner, caps, defaultModel: "claude-sonnet-4-5");

        await sut.GetResponseAsync([], OptionsWithTools(modelId: "claude-haiku-3"));

        caps.LastModel.Should().Be("claude-haiku-3");
    }

    // ---- Case 10: Composition-order test through real ChatClientBuilder ----

    [Fact]
    public async Task ChatClientBuilder_composition_invokes_capability_decorator_before_function_invocation()
    {
        // Verifies the actual ChatClientBuilder pipeline: .Use(capability).UseFunctionInvocation()
        // produces capability-OUTERMOST nesting. Asserts wiring + ordering + short-circuit
        // in one go. If a future M.E.AI version reverses Build() semantics or someone
        // re-orders the .Use(...) calls, this test fails BEFORE the AC2 gate goes silent.
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.UnavailableForToolCalling);

        var toolInvocationCount = 0;
        AIFunction throwingTool = AIFunctionFactory.Create(
            () => { toolInvocationCount++; throw new InvalidOperationException("tool MUST NOT be invoked"); },
            name: "should_not_run");

        var pipeline = new ChatClientBuilder(inner)
            .Use(c => new CapabilityEnforcingChatClient(
                c, AiProviderId.Anthropic, caps, "claude-sonnet-4-5",
                NullLogger<CapabilityEnforcingChatClient>.Instance))
            .UseFunctionInvocation()
            .Build();

        // Outermost handler MUST be the capability decorator; reversal of this
        // assertion means UseFunctionInvocation would run BEFORE the AC2 gate.
        pipeline.Should().BeOfType<CapabilityEnforcingChatClient>();

        var options = new ChatOptions { Tools = [throwingTool] };

        var act = async () => await pipeline.GetResponseAsync([], options);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.GetResponseCallCount.Should().Be(0);
        toolInvocationCount.Should().Be(0);
    }

    // ---- Case 11: Ctor guard [Theory] for configuredDefaultModel ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ctor_throws_ArgumentException_for_null_empty_or_whitespace_default_model(string? defaultModel)
    {
        var inner = new RecordingChatClient();
        var caps = new StubCapabilities(AiStructuredOutputMode.SchemaBoundStructuredOutput);

        Action act = () => _ = new CapabilityEnforcingChatClient(
            inner,
            AiProviderId.Anthropic,
            caps,
            defaultModel!,
            NullLogger<CapabilityEnforcingChatClient>.Instance);

        act.Should().Throw<ArgumentException>();
    }

    // ---- Case 12: DI smoke test through AddRajFinancialAi(...) ----

    [Fact]
    public void DI_smoke_resolves_IChatClientFactory_and_GetClient_succeeds_with_6_arg_ctor()
    {
        // PR-A2 widened ChatClientFactory's ctor to 6 args (added IAiProviderCapabilities
        // + ILoggerFactory). This test verifies AddRajFinancialAi(...) wires those new
        // dependencies and that GetClient(Anthropic) succeeds with a fake provider that
        // sidesteps the real Anthropic API key requirement.
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [RequiredAiSettings.DefaultProviderKey] = "Anthropic",
                [RequiredAiSettings.ProviderModelKey] = RequiredAiSettings.Model,
                [RequiredAiSettings.ProviderApiKeyEnvVarKey] = RequiredAiSettings.ApiKeyEnvironmentVariable,
                [RequiredAiSettings.CapabilityModelKey] = RequiredAiSettings.Model,
                [RequiredAiSettings.CapabilityStructuredOutputModeKey] = nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput),
                // AiTelemetryRedactorOptions requires a 32-char secret.
                [RequiredAiSettings.RedactorMerchantHashSecretKey] = new string('p', RequiredAiSettings.SecretLength),
                [RequiredAiSettings.RedactorHmacPrefixLengthKey] = RequiredAiSettings.HmacPrefixLength,
                [StorageConfigurationKeys.ConfirmStorageType] = nameof(AiConfirmTokenStorageType.InMemory),
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddRajFinancialAi(config);
        // Override the (production) Anthropic adapter with a fake provider so we don't
        // need a real API key. Also skips startup validation of provider availability
        // because ChatClientFactory.GetClient resolves IChatClientProvider from DI.
        services.AddSingleton<IChatClientProvider>(
            new FakeChatClientProvider(AiProviderId.Anthropic, _ => new FakeChatClient("smoke")));

        var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IChatClientFactory>();

        var client = factory.GetClient(AiProviderId.Anthropic);

        client.Should().NotBeNull();
        // Decorator wraps unconditionally — the returned client is the capability decorator,
        // not the raw fake.
        client.Should().NotBeOfType<FakeChatClient>();
    }
}
