using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Citation;

/// <summary>
/// PR-A4 retry semantics for <see cref="CitationValidatingChatClient"/>.
/// Cases:
///   1.  Budget == 0 short-circuits; no retry, original exception rethrown.
///   2.  Mode != JsonModeWithValidationRetry short-circuits.
///   3.  Tools present (via Tools collection) short-circuits.
///   4.  Tools present (via ToolMode.Auto) short-circuits.
///   5.  Retry succeeds — second response is valid; CitationRetry counter +1;
///       CitationValidationFailed counter +1 (from first ValidateOrThrow);
///       EventId 8109 emitted.
///   6.  Retry exhausts — both responses invalid; throws SECOND exception;
///       CitationValidationFailed counter +2; CitationRetry counter +1.
///   7.  Corrective system message inserted after existing system messages
///       and before user turns; retry options have Tools cleared and
///       ToolMode=NoneChatToolMode.
///   8.  Bypass token short-circuits everything — no validation, no retry,
///       no counters, inner called once.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class CitationValidatingChatClientRetryTests
{
    // ---- Test doubles ----

    /// <summary>
    /// Sequence-aware stub: each call dequeues the next response text and
    /// records (messages, options) for later assertion. Throws if the queue
    /// is empty (catches over-invocation regressions).
    /// </summary>
    private sealed class SequenceStubChatClient : IChatClient
    {
        private readonly Queue<string> _responses;

        public SequenceStubChatClient(params string[] responses)
        {
            _responses = new Queue<string>(responses);
        }

        public List<(IList<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            // Materialize so the captured copy is stable even if the caller
            // passed a single-shot enumerable.
            var snapshot = messages as IList<ChatMessage> ?? [.. messages];
            Calls.Add((snapshot, options));

            if (_responses.Count == 0)
            {
                throw new InvalidOperationException(
                    "SequenceStubChatClient: response queue exhausted.");
            }

            var text = _responses.Dequeue();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubAccessor : IAiRequestContextAccessor
    {
        public AiRequestContext? Current { get; set; }
    }

    private sealed class TestOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        // Copilot review (PR #116, thread PRRT_kwDOF9HAas6Ax92v):
        // IOptionsMonitor<T>.OnChange contract returns a non-null IDisposable.
        // Returning null risks NullReferenceException in any code under test
        // that registers and later disposes the change token. Return a
        // no-op disposable instead.
        public IDisposable OnChange(Action<AiOptions, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }

    private sealed class StubCapabilities(AiStructuredOutputMode mode) : IAiProviderCapabilities
    {
        public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model) => mode;
    }

    private sealed class CapturingMeterListener : IDisposable
    {
        private readonly MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        public ConcurrentQueue<(string Name, long Value)> Counters { get; } = new();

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
            _listener.SetMeasurementEventCallback<long>((inst, val, _, _) =>
            {
                if (_scope.IsCurrent)
                    Counters.Enqueue((inst.Name, val));
            });
            _listener.Start();
        }

        public long Sum(string name) =>
            Counters.Where(c => c.Name == name).Sum(c => c.Value);

        public void Dispose() => _listener.Dispose();
    }

    private sealed class CapturingActivityListener : IDisposable
    {
        private readonly ActivityListener _listener;
        private readonly TelemetryTestScope _scope = new();
        public List<Activity> Activities { get; } = [];

        public CapturingActivityListener()
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = src => src.Name == "RajFinancial.Api.Ai",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                    _scope.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
                ActivityStopped = a =>
                {
                    if (_scope.IsCurrent)
                        Activities.Add(a);
                },
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public void Dispose() => _listener.Dispose();
    }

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

    private const string DefaultModelForTests = "claude-sonnet-4-5-20250929";
    private const int RetryAttemptedEventId = 8109;
    private const string CitationValidationFailedCounter = "ai.safety.citation_validation_failed.count";
    private const string CitationRetryCounter = "ai.safety.citation_retry.count";

    private static CitationValidatingChatClient Decorator(
        IChatClient inner,
        AiStructuredOutputMode mode = AiStructuredOutputMode.JsonModeWithValidationRetry,
        int retryBudget = 1,
        IAiRequestContextAccessor? accessor = null,
        ILogger<CitationValidatingChatClient>? logger = null)
    {
        var options = new AiOptions();
        options.Safety.CitationRetryBudget = retryBudget;

        return new CitationValidatingChatClient(
            inner,
            AiProviderId.Anthropic,
            accessor ?? new StubAccessor(),
            DefaultModelForTests,
            new TestOptionsMonitor(options),
            new StubCapabilities(mode),
            logger ?? NullLogger<CitationValidatingChatClient>.Instance);
    }

    private static string ValidPayload(string answer = "Your balance is $1,234.56.", decimal value = 1234.56m)
    {
        var payload = new AiAnsweredQuestion
        {
            Question = "What is my balance?",
            Answer = answer,
            Citations =
            [
                new AiCitation
                {
                    SourceId = "acct-1",
                    SourceLabel = "Checking",
                    Value = value,
                    CurrencyCode = "USD",
                },
            ],
        };
        return JsonSerializer.Serialize(payload);
    }

    /// <summary>
    /// Payload whose answer mentions a numeric ($9,999.99) NOT present in
    /// citations — guaranteed UncitedNumeric failure.
    /// </summary>
    private static string UncitedNumericPayload() =>
        ValidPayload(answer: "Your balance is $9,999.99.", value: 1234.56m);

    // ---- Case 1: budget == 0 short-circuits ----

    [Fact]
    public async Task Budget_zero_rethrows_first_failure_without_retry()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload());
        using var meter = new CapturingMeterListener();
        var sut = Decorator(inner, retryBudget: 0);

        var act = async () => await sut.GetResponseAsync([]);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.Calls.Should().HaveCount(1);
        meter.Sum(CitationRetryCounter).Should().Be(0);
        meter.Sum(CitationValidationFailedCounter).Should().Be(1);
    }

    // ---- Case 2: mode != JsonMode short-circuits ----

    [Fact]
    public async Task Mode_SchemaBound_rethrows_without_retry()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload());
        using var meter = new CapturingMeterListener();
        var sut = Decorator(inner, mode: AiStructuredOutputMode.SchemaBoundStructuredOutput);

        var act = async () => await sut.GetResponseAsync([]);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.Calls.Should().HaveCount(1);
        meter.Sum(CitationRetryCounter).Should().Be(0);
    }

    // ---- Case 3: tools present (Tools collection) short-circuits ----

    [Fact]
    public async Task Tools_collection_present_rethrows_without_retry()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload());
        using var meter = new CapturingMeterListener();
        var sut = Decorator(inner);

        var fakeTool = AIFunctionFactory.Create((string x) => x, "echo");
        var options = new ChatOptions { Tools = [fakeTool] };

        var act = async () => await sut.GetResponseAsync([], options);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.Calls.Should().HaveCount(1);
        meter.Sum(CitationRetryCounter).Should().Be(0);
    }

    // ---- Case 4: tools present (ToolMode != None) short-circuits ----

    [Fact]
    public async Task Tools_via_ToolMode_Auto_rethrows_without_retry()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload());
        using var meter = new CapturingMeterListener();
        var sut = Decorator(inner);

        var options = new ChatOptions { ToolMode = ChatToolMode.Auto };

        var act = async () => await sut.GetResponseAsync([], options);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        inner.Calls.Should().HaveCount(1);
        meter.Sum(CitationRetryCounter).Should().Be(0);
    }

    // ---- Case 5: retry succeeds ----

    [Fact]
    public async Task Retry_succeeds_returns_second_response_and_emits_telemetry()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload(), ValidPayload());
        using var meter = new CapturingMeterListener();
        using var activities = new CapturingActivityListener();
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
        inner.Calls.Should().HaveCount(2);
        meter.Sum(CitationValidationFailedCounter).Should().Be(1);
        meter.Sum(CitationRetryCounter).Should().Be(1);
        logger.Entries.Should().Contain(e => e.EventId.Id == RetryAttemptedEventId);
    }

    // ---- Case 6: retry exhausts → SECOND exception ----

    [Fact]
    public async Task Retry_exhausts_throws_second_exception_and_increments_counters()
    {
        var first = UncitedNumericPayload();
        // Copilot review (PR #116, round 3, thread DuR): the second response
        // must fail with a DISTINCT FailureKind from the first so the
        // assertion on `ex.Failure.Kind` PROVES the propagated exception
        // came from the SECOND ValidateOrThrow call (post-retry), not
        // accidentally from the first. UncitedNumericPayload produces
        // FailureKind.UncitedNumeric; raw garbage produces
        // FailureKind.MalformedJson. The two are mutually exclusive at the
        // validator boundary.
        const string second = "not json at all";
        var inner = new SequenceStubChatClient(first, second);
        using var meter = new CapturingMeterListener();
        var sut = Decorator(inner);

        var act = async () => await sut.GetResponseAsync([]);

        var ex = (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which;
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
        ex.Failure.Should().NotBeNull();
        ex.Failure!.Kind.Should().Be(FailureKind.MalformedJson,
            because: "the propagated exception must come from the SECOND (post-retry) validation, " +
                     "not from the first UncitedNumeric failure that was already converted to a retry");
        inner.Calls.Should().HaveCount(2);
        meter.Sum(CitationValidationFailedCounter).Should().Be(2);
        meter.Sum(CitationRetryCounter).Should().Be(1);
    }

    // ---- Case 7: corrective system message + retry options shape ----

    [Fact]
    public async Task Retry_inserts_corrective_system_message_after_existing_systems_and_clears_tools()
    {
        var inner = new SequenceStubChatClient(UncitedNumericPayload(), ValidPayload());
        var sut = Decorator(inner);

        var originalMessages = new List<ChatMessage>
        {
            new(ChatRole.System, "You are a helpful financial assistant."),
            new(ChatRole.System, "Always cite sources."),
            new(ChatRole.User, "What is my balance?"),
        };
        var fakeTool = AIFunctionFactory.Create((string x) => x, "echo");
        var originalOptions = new ChatOptions
        {
            Tools = [fakeTool],
            ToolMode = ChatToolMode.Auto,
            Temperature = 0.5f,
            ModelId = "override-model",
        };

        // Note: HasTools(originalOptions) is true → ShouldRetry returns false.
        // To actually exercise the retry corrective-message path, the original
        // request must NOT have tools. So drop tools from the originalOptions
        // for this assertion.
        originalOptions.Tools = null;
        originalOptions.ToolMode = null;

        await sut.GetResponseAsync(originalMessages, originalOptions);

        inner.Calls.Should().HaveCount(2);

        var (retryMessages, retryOptions) = inner.Calls[1];

        // Corrective system inserted at index 2 (after both leading system
        // messages, before the user turn).
        retryMessages.Should().HaveCount(4);
        retryMessages[0].Role.Should().Be(ChatRole.System);
        retryMessages[0].Text.Should().Contain("financial assistant");
        retryMessages[1].Role.Should().Be(ChatRole.System);
        retryMessages[1].Text.Should().Contain("Always cite");
        retryMessages[2].Role.Should().Be(ChatRole.System);
        retryMessages[2].Text.Should().NotBeNullOrWhiteSpace();
        retryMessages[3].Role.Should().Be(ChatRole.User);

        retryOptions.Should().NotBeNull();
        (retryOptions!.Tools is null || retryOptions.Tools.Count == 0).Should().BeTrue();
        retryOptions.ToolMode.Should().BeOfType<NoneChatToolMode>();
        // Other settings preserved.
        retryOptions.Temperature.Should().Be(0.5f);
        retryOptions.ModelId.Should().Be("override-model");
    }

    // ---- Case 7b: trailing System message must NOT shift insertion point ----

    [Fact]
    public async Task Retry_inserts_corrective_system_only_after_LEADING_system_block()
    {
        // Regression: a System message that appears AFTER a user/assistant turn
        // (e.g. mid-conversation provider directive) must NOT shift the
        // corrective-prompt insertion point. The corrective prompt belongs at
        // the boundary between the leading system block and the first
        // user/assistant turn — not appended later.
        var inner = new SequenceStubChatClient(UncitedNumericPayload(), ValidPayload());
        var sut = Decorator(inner);

        var originalMessages = new List<ChatMessage>
        {
            new(ChatRole.System, "Leading system."),
            new(ChatRole.User, "First user turn."),
            new(ChatRole.Assistant, "First assistant turn."),
            new(ChatRole.System, "Mid-conversation system note."),
            new(ChatRole.User, "Second user turn."),
        };

        await sut.GetResponseAsync(originalMessages, new ChatOptions());

        inner.Calls.Should().HaveCount(2);
        var (retryMessages, _) = inner.Calls[1];

        // Original 5 messages + 1 corrective inserted at index 1 (after the
        // single leading system, before the first user turn).
        retryMessages.Should().HaveCount(6);
        retryMessages[0].Role.Should().Be(ChatRole.System);
        retryMessages[0].Text.Should().Contain("Leading system.");
        retryMessages[1].Role.Should().Be(ChatRole.System);
        retryMessages[1].Text.Should().NotBeNullOrWhiteSpace();
        retryMessages[1].Text.Should().NotContain("Leading system.");
        retryMessages[1].Text.Should().NotContain("Mid-conversation");
        retryMessages[2].Role.Should().Be(ChatRole.User);
        retryMessages[2].Text.Should().Contain("First user turn.");
        retryMessages[3].Role.Should().Be(ChatRole.Assistant);
        retryMessages[4].Role.Should().Be(ChatRole.System);
        retryMessages[4].Text.Should().Contain("Mid-conversation");
        retryMessages[5].Role.Should().Be(ChatRole.User);
        retryMessages[5].Text.Should().Contain("Second user turn.");
    }

    // ---- Case 8: bypass token short-circuits everything ----

    [Fact]
    public async Task Bypass_token_short_circuits_validation_and_retry()
    {
        // Even though the response is invalid, the bypass token at the top of
        // GetResponseAsync prevents validation from ever running.
        var inner = new SequenceStubChatClient(UncitedNumericPayload());
        using var meter = new CapturingMeterListener();
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        var options = new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [AiSafetyErrorCodes.BypassCitationValidationKey] = true,
            },
        };

        var response = await sut.GetResponseAsync([], options);

        response.Should().NotBeNull();
        inner.Calls.Should().HaveCount(1);
        meter.Sum(CitationValidationFailedCounter).Should().Be(0);
        meter.Sum(CitationRetryCounter).Should().Be(0);
        logger.Entries.Should().NotContain(e => e.EventId.Id == RetryAttemptedEventId);
    }
}
