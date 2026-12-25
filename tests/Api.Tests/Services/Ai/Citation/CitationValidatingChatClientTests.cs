using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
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
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Citation;

/// <summary>
/// Unit tests for <see cref="CitationValidatingChatClient"/> (B2 AB#649 AC1).
/// Cases:
///   1.  Happy path — valid AiAnsweredQuestion JSON → returns inner response
///   2.  Empty/whitespace Text → SchemaMismatch + throws
///   3.  Malformed JSON → MalformedJson + throws
///   4.  null deserialize ("null") → SchemaMismatch + throws
///   5.  Uncited numeric in answer → throws with FailureKind=UncitedNumeric
///   6.  GetStreamingResponseAsync → throws SYNCHRONOUSLY (NOT on first MoveNextAsync)
///   7.  Activity span emitted with reject outcome on validation failure
///   8.  Counter incremented (CitationValidationFailed) on rejection;
///       BypassAttempt is NOT fired here (catch-all reserved for AC8 host-
///       level invariant violations — see AiSafetyTelemetry).
///   9.  Caller hash captured from accessor when present
///   10. Caller hash null-safe when accessor.Current is null
///   11. Ctor guard — null accessor throws
///   12. Ctor guard — null logger throws
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class CitationValidatingChatClientTests
{
    // ---- Test doubles ----

    private sealed class StubChatClient : IChatClient
    {
        public string? ResponseText { get; init; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var resp = new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText ?? string.Empty));
            return Task.FromResult(resp);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Empty();

        private static async IAsyncEnumerable<ChatResponseUpdate> Empty()
        {
            await Task.CompletedTask;
            yield break;
        }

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
        // Copilot review (PR #116, thread PRRT_kwDOF9HAas6Ax92n):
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

    private sealed class StubCapabilities(AiStructuredOutputMode mode = AiStructuredOutputMode.SchemaBoundStructuredOutput)
        : IAiProviderCapabilities
    {
        public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model) => mode;
    }

    private static IOptionsMonitor<AiOptions> DefaultMonitor() => new TestOptionsMonitor(new AiOptions());

    private sealed class CapturingMeterListener : IDisposable
    {
        private readonly MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        public ConcurrentQueue<(string Name, long Value, KeyValuePair<string, object?>[] Tags)> Counters { get; } = new();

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
                    Counters.Enqueue((inst.Name, val, tags.ToArray()));
            });
            _listener.Start();
        }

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

    private static CitationValidatingChatClient Decorator(
        IChatClient inner,
        IAiRequestContextAccessor? accessor = null,
        ILogger<CitationValidatingChatClient>? logger = null,
        string? configuredDefaultModel = null,
        IOptionsMonitor<AiOptions>? optionsMonitor = null,
        IAiProviderCapabilities? capabilities = null) =>
        new(
            inner,
            AiProviderId.Anthropic,
            accessor ?? new StubAccessor(),
            configuredDefaultModel ?? DefaultModelForTests,
            optionsMonitor ?? DefaultMonitor(),
            capabilities ?? new StubCapabilities(),
            logger ?? NullLogger<CitationValidatingChatClient>.Instance);

    private static string ValidPayload()
    {
        var payload = new AiAnsweredQuestion
        {
            Question = "What is my balance?",
            Answer = "Your balance is $1,234.56.",
            Citations =
            [
                new AiCitation
                {
                    SourceId = "acct-1",
                    SourceLabel = "Checking",
                    Value = 1234.56m,
                    CurrencyCode = "USD",
                },
            ],
        };
        return JsonSerializer.Serialize(payload);
    }

    // ---- Case 1: happy path ----

    [Fact]
    public async Task GetResponseAsync_with_valid_payload_passes_through()
    {
        var inner = new StubChatClient { ResponseText = ValidPayload() };
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
        response.Text.Should().Contain("balance");
    }

    // ---- Case 2: empty text ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task GetResponseAsync_with_empty_text_throws(string text)
    {
        var inner = new StubChatClient { ResponseText = text };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);
    }

    // ---- Case 3: malformed JSON ----

    [Fact]
    public async Task GetResponseAsync_with_malformed_json_throws_citation_failed()
    {
        var inner = new StubChatClient { ResponseText = "{not valid json" };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);

        logger.Entries.Should().Contain(e => e.EventId.Id == 8101);
        var entry = logger.Entries.First(e => e.EventId.Id == 8101);
        entry.Message.Should().Contain("MalformedJson");
        entry.Message.Should().NotContain("not valid json");
    }

    // Round-20: a well-formed JSON payload that's missing a `required`
    // member (e.g. `{}`, `{"Answer":"A"}`) throws JsonException too — but
    // mapping it to MalformedJson misclassifies a schema problem as a
    // syntax problem, skewing metrics. The dispatch must distinguish them
    // by re-parsing the payload as a raw JsonDocument in the catch.
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Answer\":\"A\"}")]
    [InlineData("{\"Question\":\"Q\"}")]
    public async Task GetResponseAsync_with_well_formed_json_missing_required_field_throws_schema_mismatch(string payload)
    {
        var inner = new StubChatClient { ResponseText = payload };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                        && e.Failure!.ReasonCode == "missing_required_property"
                        && e.Message == AiSafetyClientMessages.CitationValidationFailed);

        var entry = logger.Entries.First(e => e.EventId.Id == 8101);
        entry.Message.Should().Contain("SchemaMismatch");
        entry.Message.Should().NotContain("MalformedJson");
    }

    [Theory]
    [InlineData("{not valid json")]
    [InlineData("this is not json at all")]
    [InlineData("{\"Answer\":\"A\",\"Question\":\"Q\",\"Citations\":[")]
    public async Task GetResponseAsync_with_truly_malformed_json_still_throws_malformed_json(string payload)
    {
        var inner = new StubChatClient { ResponseText = payload };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                        && e.Failure!.ReasonCode == "invalid_json"
                        && e.Message == AiSafetyClientMessages.CitationValidationFailed);

        var entry = logger.Entries.First(e => e.EventId.Id == 8101);
        entry.Message.Should().Contain("MalformedJson");
    }

    // ---- Case 4: null payload ----

    [Fact]
    public async Task GetResponseAsync_with_null_payload_throws()
    {
        var inner = new StubChatClient { ResponseText = "null" };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>();
    }

    // Round-10: deserialize success doesn't guarantee a usable shape — a JSON
    // payload with an explicitly null/empty Answer, null/empty Question, or
    // null Citations sails past System.Text.Json's `required` enforcement.
    // Each of these is a SchemaMismatch and must fail-closed BEFORE handing
    // the parsed object to AiCitationValidator.
    [Theory]
    [InlineData("{\"Answer\":null,\"Question\":\"Q\",\"Citations\":[]}")]
    [InlineData("{\"Answer\":\"\",\"Question\":\"Q\",\"Citations\":[]}")]
    [InlineData("{\"Answer\":\"   \",\"Question\":\"Q\",\"Citations\":[]}")]
    public async Task GetResponseAsync_with_missing_answer_throws_schema_mismatch(string payload)
    {
        var inner = new StubChatClient { ResponseText = payload };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                        && e.Failure!.ReasonCode == "missing_answer"
                        && e.Message == AiSafetyClientMessages.CitationValidationFailed);
    }

    [Theory]
    [InlineData("{\"Answer\":\"A\",\"Question\":null,\"Citations\":[]}")]
    [InlineData("{\"Answer\":\"A\",\"Question\":\"\",\"Citations\":[]}")]
    [InlineData("{\"Answer\":\"A\",\"Question\":\"   \",\"Citations\":[]}")]
    public async Task GetResponseAsync_with_missing_question_throws_schema_mismatch(string payload)
    {
        var inner = new StubChatClient { ResponseText = payload };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                        && e.Failure!.ReasonCode == "missing_question"
                        && e.Message == AiSafetyClientMessages.CitationValidationFailed);
    }

    [Fact]
    public async Task GetResponseAsync_with_null_citations_throws_schema_mismatch()
    {
        const string payload = "{\"Answer\":\"A\",\"Question\":\"Q\",\"Citations\":null}";
        var inner = new StubChatClient { ResponseText = payload };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                        && e.Failure!.ReasonCode == "null_citations"
                        && e.Message == AiSafetyClientMessages.CitationValidationFailed);
    }

    // ---- Case 5: uncited numeric ----

    [Fact]
    public async Task GetResponseAsync_with_uncited_numeric_throws_uncited_kind()
    {
        var payload = new AiAnsweredQuestion
        {
            Question = "Q",
            Answer = "Your balance is $9,999.00.",
            Citations =
            [
                new AiCitation
                {
                    SourceId = "x",
                    SourceLabel = "Checking",
                    Value = 1234.56m,
                    CurrencyCode = "USD",
                },
            ],
        };
        var inner = new StubChatClient { ResponseText = JsonSerializer.Serialize(payload) };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);

        logger.Entries.Should().Contain(e => e.EventId.Id == 8101 && e.Message.Contains("UncitedNumeric"));
    }

    // ---- Case 6: streaming throws synchronously ----

    [Fact]
    public void GetStreamingResponseAsync_throws_synchronously_before_enumeration()
    {
        var inner = new StubChatClient();
        var sut = Decorator(inner);

        Action act = () => sut.GetStreamingResponseAsync([]);

        act.Should().Throw<AiSafetyInvariantViolationException>()
            .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.StreamingNotSupported);
    }

    [Fact]
    public void GetStreamingResponseAsync_logs_event_8108()
    {
        var inner = new StubChatClient();
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, logger: logger);

        FluentActions.Invoking(() => sut.GetStreamingResponseAsync([])).Should().Throw<AiSafetyInvariantViolationException>();

        logger.Entries.Should().Contain(e => e.EventId.Id == 8108);
    }

    // ---- Case 7: Activity span on rejection ----

    [Fact]
    public async Task Validation_failure_emits_activity_with_reject_outcome()
    {
        using var activities = new CapturingActivityListener();
        var inner = new StubChatClient { ResponseText = "{not json" };
        var sut = Decorator(inner);

        await FluentActions.Awaiting(() => sut.GetResponseAsync([])).Should().ThrowAsync<AiSafetyInvariantViolationException>();

        activities.Activities.Should().Contain(a =>
            a.OperationName == AiSafetyTelemetry.SpanValidateResponse);
        var span = activities.Activities.First(a =>
            a.OperationName == AiSafetyTelemetry.SpanValidateResponse);
        span.Tags.Should().Contain(t =>
            t.Key == AiSafetyTelemetry.TagOutcome && t.Value == AiSafetyTelemetry.OutcomeReject);
        span.Tags.Should().Contain(t =>
            t.Key == AiSafetyTelemetry.TagSafetyInvariant
            && t.Value == AiSafetyTelemetry.InvariantNumericTraceability);
    }

    // Round-12: ai.model must fall back to the configured default when
    // ChatOptions.ModelId is null. Provider adapters apply ModelId via
    // .ConfigureOptions(...) AFTER outer decorators run, so without this
    // fallback the activity tag would be null on most real requests.
    [Fact]
    public async Task Validation_failure_tags_ai_model_using_configured_default_when_options_modelid_null()
    {
        using var activities = new CapturingActivityListener();
        var inner = new StubChatClient { ResponseText = "{not json" };
        const string ConfiguredDefault = "claude-test-model-9999";
        var sut = Decorator(inner, configuredDefaultModel: ConfiguredDefault);

        // ChatOptions intentionally omitted so options?.ModelId is null.
        await FluentActions.Awaiting(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>();

        var span = activities.Activities.First(a =>
            a.OperationName == AiSafetyTelemetry.SpanValidateResponse);
        span.Tags.Should().Contain(t =>
            t.Key == AiSafetyTelemetry.TagAiModel
            && t.Value as string == ConfiguredDefault);
    }

    [Fact]
    public async Task Validation_failure_tags_ai_model_using_options_when_set()
    {
        using var activities = new CapturingActivityListener();
        var inner = new StubChatClient { ResponseText = "{not json" };
        var sut = Decorator(inner, configuredDefaultModel: "unused-default");

        var options = new ChatOptions { ModelId = "explicit-override-model" };
        await FluentActions.Awaiting(() => sut.GetResponseAsync([], options))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>();

        var span = activities.Activities.First(a =>
            a.OperationName == AiSafetyTelemetry.SpanValidateResponse);
        span.Tags.Should().Contain(t =>
            t.Key == AiSafetyTelemetry.TagAiModel
            && t.Value as string == "explicit-override-model");
    }

    // ---- Case 8: dedicated counter incremented on rejection ----

    [Fact]
    public async Task Validation_failure_increments_citation_validation_failed_counter()
    {
        using var meter = new CapturingMeterListener();
        var inner = new StubChatClient { ResponseText = "{garbage" };
        var sut = Decorator(inner);

        await FluentActions.Awaiting(() => sut.GetResponseAsync([])).Should().ThrowAsync<AiSafetyInvariantViolationException>();

        meter.Counters.Should().Contain(c => c.Name == "ai.safety.citation_validation_failed.count");

        // BypassAttempt is the AC8 catch-all and intentionally NOT fired by
        // the citation decorator on validation failure: rejection has its
        // own counter, and the request never attempted to bypass the guard
        // (the bypass key path skips validation entirely). See Copilot
        // review round 2 — thread PRRT_kwDOF9HAas6AMYWv.
        meter.Counters.Should().NotContain(c => c.Name == "ai.safety.bypass_attempt.count");
    }

    // ---- Case 9: caller hash captured when accessor populated ----

    [Fact]
    public async Task Validation_failure_logs_caller_hash_when_accessor_populated()
    {
        var accessor = new StubAccessor
        {
            Current = new AiRequestContext(
                new ClaimsPrincipal(new ClaimsIdentity()),
                CallerSubjectHash: "hash-abc",
                RequestActivity: null,
                RequestScope: new ServiceCollection().BuildServiceProvider()),
        };
        var inner = new StubChatClient { ResponseText = "{garbage" };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        var sut = Decorator(inner, accessor: accessor, logger: logger);

        await FluentActions.Awaiting(() => sut.GetResponseAsync([])).Should().ThrowAsync<AiSafetyInvariantViolationException>();

        logger.Entries.Should().Contain(e => e.EventId.Id == 8101 && e.Message.Contains("hash-abc"));
    }

    // ---- Case 10: null-safe when accessor.Current is null ----

    [Fact]
    public async Task Validation_failure_throws_when_accessor_current_null()
    {
        var accessor = new StubAccessor { Current = null };
        var inner = new StubChatClient { ResponseText = "{garbage" };
        var sut = Decorator(inner, accessor: accessor);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);
    }

    // ---- Case 11/12: ctor guards ----

    [Fact]
    public void Ctor_with_null_accessor_throws()
    {
        Action act = () => _ = new CitationValidatingChatClient(
            new StubChatClient(),
            AiProviderId.Anthropic,
            accessor: null!,
            DefaultModelForTests,
            DefaultMonitor(),
            new StubCapabilities(),
            NullLogger<CitationValidatingChatClient>.Instance);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Ctor_with_null_logger_throws()
    {
        Action act = () => _ = new CitationValidatingChatClient(
            new StubChatClient(),
            AiProviderId.Anthropic,
            new StubAccessor(),
            DefaultModelForTests,
            DefaultMonitor(),
            new StubCapabilities(),
            logger: null!);

        act.Should().Throw<ArgumentNullException>();
    }

    // Round-12 regression guard: empty/whitespace defaults are rejected so a
    // misconfigured pipeline cannot silently fall back to the empty string
    // for the `ai.model` activity tag.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ctor_with_blank_default_model_throws(string? defaultModel)
    {
        Action act = () => _ = new CitationValidatingChatClient(
            new StubChatClient(),
            AiProviderId.Anthropic,
            new StubAccessor(),
            defaultModel!,
            DefaultMonitor(),
            new StubCapabilities(),
            NullLogger<CitationValidatingChatClient>.Instance);

        act.Should().Throw<ArgumentException>();
    }

    // ---- NEW: Bypass mechanism (Option B sentinel flag) ----

    [Fact]
    public async Task Bypass_flag_true_skips_validation_and_does_not_emit_log_or_metric()
    {
        // Even an uncited numeric in the answer should pass when bypass=true.
        var payload = JsonSerializer.Serialize(new AiAnsweredQuestion
        {
            Question = "Q?",
            Answer = "Free-text $9999 not cited.",
            Citations = [],
        });
        var inner = new StubChatClient { ResponseText = payload };
        var logger = new CapturingLogger<CitationValidatingChatClient>();
        using var meters = new CapturingMeterListener();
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
        logger.Entries.Should().NotContain(e => e.EventId.Id == 8101);
        meters.Counters.Should().NotContain(c => c.Name == "ai.safety.citation_validation_failed.count");
    }

    [Fact]
    public async Task Bypass_flag_false_validates_normally()
    {
        var payload = JsonSerializer.Serialize(new AiAnsweredQuestion
        {
            Question = "Q?",
            Answer = "Free-text $9999 not cited.",
            Citations = [],
        });
        var inner = new StubChatClient { ResponseText = payload };
        var sut = Decorator(inner);

        var options = new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [AiSafetyErrorCodes.BypassCitationValidationKey] = false,
            },
        };

        await FluentActions.Invoking(() => sut.GetResponseAsync([], options))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);
    }

    [Fact]
    public async Task Bypass_flag_missing_validates_normally()
    {
        var payload = JsonSerializer.Serialize(new AiAnsweredQuestion
        {
            Question = "Q?",
            Answer = "Free-text $9999 not cited.",
            Citations = [],
        });
        var inner = new StubChatClient { ResponseText = payload };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);
    }

    // ---- NEW: Code-fence stripping (markdown JSON fences) ----

    [Fact]
    public async Task GetResponseAsync_with_json_fenced_payload_parses()
    {
        var inner = new StubChatClient { ResponseText = "```json\n" + ValidPayload() + "\n```" };
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
    }

    [Fact]
    public async Task GetResponseAsync_with_crlf_json_fenced_payload_parses()
    {
        // Round 4: providers running on Windows hosts (or templating libraries
        // that emit CRLF newlines) wrap fences with \r\n, not \n. Without the
        // \r? in CodeFenceRegex, the otherwise-valid payload was rejected as
        // MalformedJson.
        var inner = new StubChatClient { ResponseText = "```json\r\n" + ValidPayload() + "\r\n```" };
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
    }

    [Fact]
    public async Task GetResponseAsync_with_plain_fenced_payload_parses()
    {
        var inner = new StubChatClient { ResponseText = "```\n" + ValidPayload() + "\n```" };
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
    }

    [Fact]
    public async Task GetResponseAsync_with_raw_json_unchanged_parses()
    {
        var inner = new StubChatClient { ResponseText = ValidPayload() };
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
    }

    [Fact]
    public async Task GetResponseAsync_with_leading_text_before_fence_throws_malformed()
    {
        // Whole-string regex match required; mixed content fails to parse.
        var inner = new StubChatClient { ResponseText = "Here is your answer:\n```json\n" + ValidPayload() + "\n```" };
        var sut = Decorator(inner);

        await FluentActions.Invoking(() => sut.GetResponseAsync([]))
            .Should().ThrowAsync<AiSafetyInvariantViolationException>()
            .Where(e => e.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed);
    }

    // ---- NEW: Multi-message / mixed-content response ----

    [Fact]
    public async Task GetResponseAsync_with_multi_content_message_aggregates_text()
    {
        // ChatResponse.Text aggregates TextContent across content parts within a message.
        // Splitting the JSON across two TextContent parts in one assistant message
        // should still parse correctly.
        var json = ValidPayload();
        var split = json.Length / 2;
        var part1 = json[..split];
        var part2 = json[split..];

        var inner = new MultiContentStubChatClient(part1, part2);
        var sut = Decorator(inner);

        var response = await sut.GetResponseAsync([]);

        response.Should().NotBeNull();
    }

    private sealed class MultiContentStubChatClient(string text1, string text2) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var msg = new ChatMessage(ChatRole.Assistant,
            [
                new TextContent(text1),
                new TextContent(text2),
            ]);
            return Task.FromResult(new ChatResponse([msg]));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Empty();

        private static async IAsyncEnumerable<ChatResponseUpdate> Empty()
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
