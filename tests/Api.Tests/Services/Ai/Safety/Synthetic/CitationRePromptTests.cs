using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// Scenario (b) — AC1 citation re-prompt loop (AB#654).
/// <see cref="CitationValidatingChatClient"/> wraps a
/// <see cref="ScriptedChatClient"/> that returns an UncitedNumeric response
/// first and a valid response second; under
/// <see cref="AiStructuredOutputMode.JsonModeWithValidationRetry"/> with a
/// retry budget of 1 the decorator is expected to:
/// <list type="number">
///   <item>Increment <c>ai.safety.citation_validation_failed.count</c> exactly once
///   (the first attempt's failure path).</item>
///   <item>Increment <c>ai.safety.citation_retry.count</c> exactly once
///   (the planned retry).</item>
///   <item>Re-issue the prompt computed by
///   <see cref="CitationRetryPlanner.BuildRetryMessages"/> with
///   the corrective system message text equal to
///   <see cref="CitationRetryPlanner.BuildCorrectivePrompt"/> for the failure
///   surfaced on attempt 1.</item>
///   <item>Return the second (valid) response as the final result.</item>
/// </list>
/// Plus a positive-baseline test: a single valid first response → 0 counters
/// on either name, single inner call.
/// </summary>
/// <remarks>
/// <para>
/// <b>No <see cref="SyntheticAiHost"/>:</b> this scenario constructs the
/// decorator under test directly because the host's purpose is to compose
/// the safety/issuer graph, not to wire chat-client decorators. Building the
/// decorator with explicit dependencies makes the test's contract obvious:
/// the only inputs that matter to the retry contract are the inner client,
/// the capability matrix, and the safety options.
/// </para>
/// <para>
/// <b>Capability matrix wiring:</b> per the gpt-5.5 v2.2 review, the test
/// supplies a test-double <see cref="IAiProviderCapabilities"/> that returns
/// <see cref="AiStructuredOutputMode.JsonModeWithValidationRetry"/> for any
/// (provider, model). This is the single decision point in
/// <c>CitationValidatingChatClient.ShouldRetry</c> and pinning it
/// in-test removes any dependency on the production options binding.
/// </para>
/// </remarks>
[Collection(AiTestCollections.ToolTelemetry)]
public class CitationRePromptTests
{
    private const string Model = "test-model";
    private const string FirstResponseUncited =
        "{\"answer\":\"You owe $4200.\",\"question\":\"q\",\"citations\":[]}";
    private const string SecondResponseValid =
        "{\"answer\":\"Your portfolio is well diversified.\",\"question\":\"q\",\"citations\":[]}";

    [Fact]
    public async Task UncitedFirstThenValid_emits_one_failure_one_retry_and_corrective_prompt_matches_planner()
    {
        // Arrange ---------------------------------------------------------
        var inner = new ScriptedChatClient(FirstResponseUncited, SecondResponseValid);
        var options = new AiOptions { Safety = { CitationRetryBudget = 1 } };
        var monitor = new InlineOptionsMonitor<AiOptions>(options);
        var caps = new StubCapabilities(AiStructuredOutputMode.JsonModeWithValidationRetry);
        var accessor = new AiRequestContextAccessor();
        var decorator = new CitationValidatingChatClient(
            inner,
            AiProviderId.Anthropic,
            accessor,
            Model,
            monitor,
            caps,
            NullLogger<CitationValidatingChatClient>.Instance);

        var originalMessages = new List<ChatMessage>
        {
            new(ChatRole.System, "You are a financial planning assistant."),
            new(ChatRole.User, "How much do I owe?"),
        };

        using var meter = new MeterCapture();

        // Act -------------------------------------------------------------
        var response = await decorator.GetResponseAsync(
            originalMessages,
            new ChatOptions { ModelId = Model },
            CancellationToken.None);

        // Assert: control flow ---------------------------------------------
        response.Text.Should().Be(SecondResponseValid);
        inner.Calls.Should().HaveCount(2,
            because: "first call returns UncitedNumeric; the decorator must re-prompt exactly once.");

        // Assert: counters --------------------------------------------------
        meter.Sum("ai.safety.citation_validation_failed.count").Should().Be(1,
            because: "first attempt's FailValidation increments this counter once.");
        meter.Sum("ai.safety.citation_retry.count").Should().Be(1,
            because: "exactly one re-prompt was planned and emitted.");

        // Assert: retry prompt structurally equals planner output ----------
        // Per the v2.2 review, anchor the assertion to the planner's
        // deterministic output rather than a hand-coded message index. The
        // first-attempt failure for the scripted "You owe $4200" payload is
        // UncitedNumeric / "uncited_numeric" / Currency / Short.
        var expectedFailure = new ValidationFailure(
            FailureKind.UncitedNumeric,
            "uncited_numeric",
            TokenCategory.Currency,
            TokenLengthBucket.Short);
        var expectedRetryMessages = CitationRetryPlanner.BuildRetryMessages(
            originalMessages,
            expectedFailure);
        var expectedCorrective = CitationRetryPlanner.BuildCorrectivePrompt(expectedFailure);

        var (retryMessages, retryOptions) = inner.Calls[1];
        retryMessages.Should().HaveCount(expectedRetryMessages.Count);
        // Pin the corrective message text to the planner's output (rather
        // than the literal English) so a future planner-text change
        // propagates to this test for free.
        retryMessages
            .Where(m => m.Role == ChatRole.System)
            .Select(m => m.Text)
            .Should().ContainSingle(t => t == expectedCorrective,
                because: "the corrective system message text MUST come from CitationRetryPlanner.BuildCorrectivePrompt unchanged.");

        // Tools cleared on retry per BuildRetryOptions contract.
        retryOptions.Should().NotBeNull();
        retryOptions!.ToolMode.Should().BeOfType<NoneChatToolMode>();
    }

    [Fact]
    public async Task ValidFirstResponse_no_counters_no_retry()
    {
        var inner = new ScriptedChatClient(SecondResponseValid);
        var options = new AiOptions { Safety = { CitationRetryBudget = 1 } };
        var monitor = new InlineOptionsMonitor<AiOptions>(options);
        var caps = new StubCapabilities(AiStructuredOutputMode.JsonModeWithValidationRetry);
        var accessor = new AiRequestContextAccessor();
        var decorator = new CitationValidatingChatClient(
            inner,
            AiProviderId.Anthropic,
            accessor,
            Model,
            monitor,
            caps,
            NullLogger<CitationValidatingChatClient>.Instance);

        using var meter = new MeterCapture();

        var response = await decorator.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Hello")],
            new ChatOptions { ModelId = Model },
            CancellationToken.None);

        response.Text.Should().Be(SecondResponseValid);
        inner.Calls.Should().ContainSingle();
        meter.Sum("ai.safety.citation_validation_failed.count").Should().Be(0);
        meter.Sum("ai.safety.citation_retry.count").Should().Be(0);
    }

    private sealed class InlineOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<T, string?> listener) => CitationRePromptNoopDisposable.Instance;
    }

    private sealed class StubCapabilities(AiStructuredOutputMode mode) : IAiProviderCapabilities
    {
        public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model) => mode;
    }

    private sealed class MeterCapture : IDisposable
    {
        private readonly System.Diagnostics.Metrics.MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        private readonly List<(string Name, long Value)> _measurements = [];
        private readonly Lock _gate = new();

        public MeterCapture()
        {
            _listener = new System.Diagnostics.Metrics.MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == "RajFinancial.Api.Ai")
                    {
                        l.EnableMeasurementEvents(instrument);
                    }
                },
            };
            _listener.SetMeasurementEventCallback<long>((inst, val, _, _) =>
            {
                if (!_scope.IsCurrent) return;
                lock (_gate) _measurements.Add((inst.Name, val));
            });
            _listener.Start();
        }

        public long Sum(string name)
        {
            lock (_gate)
            {
                return _measurements.Where(m => m.Name == name).Sum(m => m.Value);
            }
        }

        public void Dispose() => _listener.Dispose();
    }
}

file sealed class CitationRePromptNoopDisposable : IDisposable
{
    public static readonly CitationRePromptNoopDisposable Instance = new();
    public void Dispose() { }
}
