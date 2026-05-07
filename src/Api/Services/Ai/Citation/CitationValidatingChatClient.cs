using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Citation;

/// <summary>
/// Delegating <see cref="IChatClient"/> decorator that enforces the numeric
/// traceability invariant (B2 AB#649 AC1): every numeric token in the model's
/// final answer MUST appear as a typed citation value in
/// <see cref="AiAnsweredQuestion.Citations"/>. Validation runs unconditionally
/// on every <c>GetResponseAsync</c> call regardless of structured-output mode;
/// streaming is rejected fail-closed because partial deltas cannot be
/// citation-validated (v3 blocker #5).
/// </summary>
/// <remarks>
/// <para>
/// <b>Composition order (load-bearing):</b> registered via
/// <see cref="ChatClientBuilder.Use(Func{IChatClient, IChatClient})"/> AFTER
/// <c>CapabilityEnforcingChatClient</c> and BEFORE
/// <c>UseFunctionInvocation()</c>. Capability stays outermost so an
/// invalid-(provider, model) request surfaces
/// <see cref="AiSafetyErrorCodes.ProviderLacksStructuredOutput"/> instead of
/// being masked by the streaming gate (v3 blocker #2).
/// </para>
/// <para>
/// <b>Streaming:</b> <c>GetStreamingResponseAsync</c> is a synchronous wrapper
/// that throws <see cref="AiSafetyInvariantViolationException"/> with
/// <see cref="AiSafetyErrorCodes.StreamingNotSupported"/> BEFORE returning the
/// underlying enumerable. Async-iterator semantics would defer the throw to
/// the first <c>MoveNextAsync()</c>, breaking the fail-closed contract.
/// </para>
/// <para>
/// <b>PII guard:</b> the validator returns enum-only failure metadata
/// (<see cref="ValidationFailure"/>: <c>FailureKind</c>, low-cardinality
/// <c>ReasonCode</c>, <c>Category</c>, <c>LengthBucket</c>). Raw response text
/// is NEVER logged. Architecture tests assert the EventId 8101 logger
/// template only references the allowlisted placeholder names.
/// </para>
/// <para>
/// <b>Telemetry:</b> on citation rejection emits
/// <see cref="AiSafetyTelemetry.CitationValidationFailed"/> tagged with
/// <see cref="AiSafetyTelemetry.InvariantNumericTraceability"/> (EventId
/// <c>8101</c>); on streaming rejection emits
/// <see cref="AiSafetyTelemetry.StreamingRejected"/> with the same invariant
/// tag (EventId <c>8108</c>). The catch-all
/// <see cref="AiSafetyTelemetry.BypassAttempt"/> counter is intentionally NOT
/// fired by this decorator: citation rejection has a dedicated counter, and a
/// streaming request is a fail-closed safety enforcement (not a caller
/// attempting to bypass anything). Per AGENTS.md telemetry hygiene,
/// <c>ai.model</c> stays on activity tags only — never a metric label.
/// </para>
/// </remarks>
internal sealed partial class CitationValidatingChatClient : DelegatingChatClient
{
    private static readonly JsonSerializerOptions DeserializeOptions = new(JsonSerializerDefaults.Web);

    // Tolerates Windows (\r\n) and Unix (\n) line endings around fence boundaries —
    // model providers vary, and \r\n-wrapped JSON would otherwise fail StripCodeFence
    // and surface as MalformedJson despite a well-formed payload.
    private static readonly Regex CodeFenceRegex = new(
        @"^\s*```(?:json)?\s*\r?\n?([\s\S]*?)\r?\n?```\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly AiProviderId _providerId;
    private readonly IAiRequestContextAccessor _accessor;
    private readonly string _configuredDefaultModel;
    private readonly ILogger<CitationValidatingChatClient> _logger;

    public CitationValidatingChatClient(
        IChatClient inner,
        AiProviderId providerId,
        IAiRequestContextAccessor accessor,
        string configuredDefaultModel,
        ILogger<CitationValidatingChatClient> logger)
        : base(inner)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuredDefaultModel);
        ArgumentNullException.ThrowIfNull(logger);

        _providerId = providerId;
        _accessor = accessor;
        _configuredDefaultModel = configuredDefaultModel;
        _logger = logger;
    }

    // Round-12: provider adapters (e.g. AnthropicChatClientProvider) inject
    // their default ModelId via .ConfigureOptions(...) AFTER outer decorators
    // run, so options?.ModelId is frequently null at this layer. Falling
    // back to the configured default keeps `ai.model` activity tags useful
    // for tracing — mirrors CapabilityEnforcingChatClient.EnforceCapability.
    private string ResolveModelTag(ChatOptions? options) =>
        !string.IsNullOrWhiteSpace(options?.ModelId)
            ? options.ModelId
            : _configuredDefaultModel;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (IsBypassed(options))
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

        ValidateOrThrow(response, options);

        return response;
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (IsBypassed(options))
        {
            return base.GetStreamingResponseAsync(messages, options, cancellationToken);
        }

        RejectStreaming(options);
        // Unreachable: RejectStreaming is [DoesNotReturn]. C# CS0161 still
        // requires every non-void path to syntactically return — [DoesNotReturn]
        // is a nullable-flow hint, not a control-flow guarantee from the compiler's
        // definite-assignment checker. Keep this throw to satisfy the compiler.
        throw new UnreachableException();
    }

    private static bool IsBypassed(ChatOptions? options)
    {
        return options?.AdditionalProperties is { } props
            && props.TryGetValue(AiSafetyErrorCodes.BypassCitationValidationKey, out var value)
            && value is bool flag
            && flag;
    }

    [DoesNotReturn]
    private void RejectStreaming(ChatOptions? options)
    {
        using var activity = AiSafetyTelemetry.ActivitySource.StartActivity(
            AiSafetyTelemetry.SpanValidateResponse,
            ActivityKind.Internal);
        activity?.SetTag(AiSafetyTelemetry.TagProviderKey, _providerId.ToString());
        activity?.SetTag(AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantNumericTraceability);
        activity?.SetTag(AiSafetyTelemetry.TagOutcome, AiSafetyTelemetry.OutcomeReject);
        activity?.SetTag(AiSafetyTelemetry.TagAiModel, ResolveModelTag(options));

        AiSafetyTelemetry.StreamingRejected.Add(
            1,
            new KeyValuePair<string, object?>(
                AiSafetyTelemetry.TagSafetyInvariant,
                AiSafetyTelemetry.InvariantNumericTraceability),
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagProviderKey, _providerId.ToString()));

        LogStreamingRejected(_providerId);

        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.StreamingNotSupported,
            "Streaming chat responses cannot be citation-validated. Use GetResponseAsync instead.");
    }

    private void ValidateOrThrow(ChatResponse response, ChatOptions? options)
    {
        using var activity = AiSafetyTelemetry.ActivitySource.StartActivity(
            AiSafetyTelemetry.SpanValidateResponse,
            ActivityKind.Internal);
        activity?.SetTag(AiSafetyTelemetry.TagProviderKey, _providerId.ToString());
        activity?.SetTag(AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantNumericTraceability);
        activity?.SetTag(AiSafetyTelemetry.TagAiModel, ResolveModelTag(options));

        var text = response.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            FailValidation(activity, AiCitationValidator.SchemaMismatch("empty_response"));
            return;
        }

        var payload = StripCodeFence(text);

        AiAnsweredQuestion? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AiAnsweredQuestion>(payload, DeserializeOptions);
        }
        catch (JsonException)
        {
            // Round-20: System.Text.Json throws JsonException for BOTH
            // syntactically invalid JSON AND schema problems on `required`
            // members (a well-formed payload missing `Answer`/`Question`/
            // `Citations`). Mapping every JsonException to MalformedJson
            // misclassifies the latter as `invalid_json`, skewing metrics
            // and obscuring real schema-mismatch failures. Re-parse the
            // payload as a raw JsonDocument: if that succeeds, the payload
            // is well-formed JSON and the original throw was a missing-
            // required-property failure — surface that as SchemaMismatch.
            try
            {
                using var _ = JsonDocument.Parse(payload);
                FailValidation(activity, AiCitationValidator.SchemaMismatch("missing_required_property"));
            }
            catch (JsonException)
            {
                FailValidation(activity, AiCitationValidator.MalformedJson("invalid_json"));
            }
            return;
        }

        if (parsed is null)
        {
            FailValidation(activity, AiCitationValidator.SchemaMismatch("null_payload"));
            return;
        }

        // Round-10: System.Text.Json's `required` enforcement only catches
        // a property that is *absent* from the JSON — a property explicitly
        // serialised as `null` (e.g. `"Answer": null`) or an empty string
        // (`"Answer": ""`) sails through deserialization. AiCitationValidator
        // currently treats a null/empty Answer as Success (no numerics to
        // check), which would let a model return `{"Answer":null,"Citations":[]}`
        // and pass safety. Explicitly fail-closed here on the missing-shape
        // cases before delegating to the numeric validator. Citations being
        // null is also a contract violation — the property has a default of
        // `[]` for in-process construction, but a JSON payload with
        // `"Citations": null` overrides that to a real null.
        if (string.IsNullOrWhiteSpace(parsed.Answer))
        {
            FailValidation(activity, AiCitationValidator.SchemaMismatch("missing_answer"));
            return;
        }
        if (string.IsNullOrWhiteSpace(parsed.Question))
        {
            FailValidation(activity, AiCitationValidator.SchemaMismatch("missing_question"));
            return;
        }
        if (parsed.Citations is null)
        {
            FailValidation(activity, AiCitationValidator.SchemaMismatch("null_citations"));
            return;
        }

        var result = AiCitationValidator.Validate(parsed);
        if (result.IsValid)
        {
            activity?.SetTag(AiSafetyTelemetry.TagOutcome, AiSafetyTelemetry.OutcomeAllow);
            return;
        }

        FailValidation(activity, result);
    }

    private void FailValidation(Activity? activity, ValidationResult result)
    {
        var failure = result.Failure!;
        activity?.SetTag(AiSafetyTelemetry.TagOutcome, AiSafetyTelemetry.OutcomeReject);

        // NOTE (Copilot review round 2 — thread PRRT_kwDOF9HAas6AMYWv):
        // Only CitationValidationFailed counts citation rejections. The
        // catch-all ai.safety.bypass_attempt.count counter (AC8) is reserved
        // for host-level safety invariant violations where a caller actively
        // tries to circumvent a guard. Incrementing it on every validation
        // failure conflated "rejection count" with "bypass attempt count" and
        // skewed alerting. The bypass sentinel path (IsBypassed == true)
        // skips this method entirely, so a request that reaches
        // FailValidation by definition did not attempt a bypass.
        AiSafetyTelemetry.CitationValidationFailed.Add(
            1,
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagProviderKey, _providerId.ToString()),
            new KeyValuePair<string, object?>(
                AiSafetyTelemetry.TagSafetyInvariant,
                AiSafetyTelemetry.InvariantNumericTraceability));

        var callerHash = _accessor.Current?.CallerSubjectHash;
        LogCitationValidationFailed(
            _providerId,
            failure.Kind,
            failure.ReasonCode,
            failure.Category,
            failure.LengthBucket,
            callerHash);

        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.CitationValidationFailed,
            $"Response failed citation validation: kind={failure.Kind} reason={failure.ReasonCode}.");
    }

    private static string StripCodeFence(string text)
    {
        var match = CodeFenceRegex.Match(text);
        return match.Success ? match.Groups[1].Value : text;
    }
}
