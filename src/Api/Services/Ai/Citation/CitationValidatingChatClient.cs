using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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
/// <b>Retry contract:</b> on validation failure, when the request is eligible
/// (see <c>ShouldRetry</c>), this decorator re-prompts the model up to
/// <c>AiSafetyOptions.CitationRetryBudget</c> times — NOT a fixed single
/// retry. A budget of 1 yields at most one re-prompt; a budget of N yields up
/// to N strict re-prompts. Each retry burns provider tokens / quota; tune the
/// budget accordingly. The final attempt's exception propagates to the caller.
/// </para>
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
    private readonly AiProviderId _providerId;
    private readonly IAiRequestContextAccessor _accessor;
    private readonly string _configuredDefaultModel;
    private readonly ILogger<CitationValidatingChatClient> _logger;
    private readonly IOptionsMonitor<AiOptions> _optionsMonitor;
    private readonly IAiProviderCapabilities _capabilities;

    public CitationValidatingChatClient(
        IChatClient inner,
        AiProviderId providerId,
        IAiRequestContextAccessor accessor,
        string configuredDefaultModel,
        IOptionsMonitor<AiOptions> optionsMonitor,
        IAiProviderCapabilities capabilities,
        ILogger<CitationValidatingChatClient> logger)
        : base(inner)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuredDefaultModel);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(logger);

        _providerId = providerId;
        _accessor = accessor;
        _configuredDefaultModel = configuredDefaultModel;
        _optionsMonitor = optionsMonitor;
        _capabilities = capabilities;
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

        // Materialize once so the retry path can re-issue the same prompt
        // without re-enumerating an upstream IEnumerable that may be
        // single-shot (LINQ projections, generators, etc.).
        var materializedMessages = messages as IList<ChatMessage> ?? [.. messages];

        // Copilot review (PR #116, thread PRRT_kwDOF9HAas6Ax92b): snapshot
        // the safety options ONCE per request so eligibility check and
        // telemetry budget log read the same value. IOptionsMonitor hot
        // reload could otherwise change CitationRetryBudget between
        // ShouldRetry() (which read CurrentValue) and the budget log,
        // producing inconsistent "eligible at budget=N, logged budget=0"
        // states within a single call.
        var safetySnapshot = _optionsMonitor.CurrentValue.Safety;

        var response = await base.GetResponseAsync(materializedMessages, options, cancellationToken).ConfigureAwait(false);

        ValidationFailure latestFailure;
        try
        {
            ValidateOrThrow(response, options);
            return response;
        }
        catch (AiSafetyInvariantViolationException firstFailure)
            when (firstFailure.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                  && firstFailure.Failure is not null
                  && ShouldRetry(options, safetySnapshot))
        {
            latestFailure = firstFailure.Failure;
        }

        // Copilot review (PR #116, round 3, thread DuG): multi-attempt retry
        // loop honoring CitationRetryBudget > 1. Each iteration rebuilds the
        // retry prompt from the ORIGINAL materializedMessages plus the LATEST
        // failure — never from prior retry messages — because
        // CitationRetryPlanner.BuildRetryMessages inserts a corrective system
        // message after the existing system block, so chaining its output
        // would stack corrective prompts on every iteration. Tools are
        // cleared on every retry (BuildRetryOptions) so the model returns
        // JSON only. The catch filter excludes the FINAL attempt
        // (`attempt < budget`) so its exception propagates directly to the
        // caller: clients see the post-retry state, and the prior failures
        // are already preserved in the per-attempt EventId 8109 log +
        // CitationRetry counter.
        var budget = safetySnapshot.CitationRetryBudget;
        for (var attempt = 1; attempt <= budget; attempt++)
        {
            var retryMessages = CitationRetryPlanner.BuildRetryMessages(materializedMessages, latestFailure);
            var retryOptions = CitationRetryPlanner.BuildRetryOptions(options);

            // Copilot review (PR #116, round 7, thread PRRT_kwDOF9HAas6AyQlE):
            // pass retryOptions (not the original options) so the ai.model tag
            // and any future option-derived telemetry tags reflect what's
            // actually being sent to the provider on the retry attempt.
            // Mirrors the round-4 fix at line 180 (ValidateOrThrow uses
            // retryOptions for the same reason).
            EmitRetryTelemetry(attempt, budget, latestFailure, retryOptions);

            var retryResponse = await base.GetResponseAsync(retryMessages, retryOptions, cancellationToken).ConfigureAwait(false);

            try
            {
                // Copilot review (PR #116, round 4, thread PRRT_kwDOF9HAas6AyKm6):
                // validate against retryOptions (the ChatOptions actually sent
                // to the provider) so telemetry tags — most notably
                // ai.model via ResolveModelTag — reflect what was emitted on
                // the retry attempt, not the original. Defends against future
                // divergence in BuildRetryOptions.
                ValidateOrThrow(retryResponse, retryOptions);
                return retryResponse;
            }
            catch (AiSafetyInvariantViolationException retryFailure)
                when (attempt < budget
                      && retryFailure.ErrorCode == AiSafetyErrorCodes.CitationValidationFailed
                      && retryFailure.Failure is not null)
            {
                latestFailure = retryFailure.Failure;
            }
        }

        // Each loop iteration either returns or (on the final attempt) lets
        // the validation exception propagate via the `when` filter. With
        // budget >= 1 (guaranteed by ShouldRetry's `safety.CitationRetryBudget <= 0`
        // short-circuit), control cannot reach this line.
        throw new UnreachableException();
    }

    /// <summary>
    /// PR-A4: decide whether the original failed request is eligible for the
    /// budgeted re-prompt loop in <see cref="GetResponseAsync"/> (up to
    /// <see cref="AiSafetyOptions.CitationRetryBudget"/> attempts, capped at
    /// <see cref="AiSafetyOptions.CitationRetryBudgetMax"/>). Short-circuits
    /// (returning false) on: budget == 0 (degrades to "no retry decorator");
    /// mode is not <see cref="AiStructuredOutputMode.JsonModeWithValidationRetry"/>;
    /// or the original request supplied tools (clearing them on retry could
    /// produce a worse answer for tool-dependent prompts — gpt-5.5 blocker).
    /// </summary>
    private bool ShouldRetry(ChatOptions? options, AiSafetyOptions safety)
    {
        if (safety.CitationRetryBudget <= 0)
        {
            return false;
        }

        if (HasTools(options))
        {
            return false;
        }

        var model = !string.IsNullOrWhiteSpace(options?.ModelId)
            ? options.ModelId
            : _configuredDefaultModel;
        var mode = _capabilities.GetStructuredOutputMode(_providerId, model);
        return mode == AiStructuredOutputMode.JsonModeWithValidationRetry;
    }

    private static bool HasTools(ChatOptions? options)
    {
        if (options is null)
        {
            return false;
        }
        if (options.Tools is { Count: > 0 })
        {
            return true;
        }
        // ToolMode.None and a null ToolMode both indicate "no tool use intended".
        // Any other ToolMode (Auto, RequireAny, RequireSpecific) signals tool intent
        // even when the Tools collection is currently empty (provider may inject).
        return options.ToolMode is not null
            && options.ToolMode is not NoneChatToolMode;
    }

    private void EmitRetryTelemetry(
        int attempt,
        int budget,
        ValidationFailure failure,
        ChatOptions? options)
    {
        // Copilot review (PR #116, round 7, thread PRRT_kwDOF9HAas6AyQlA):
        // dedicated SpanCitationRetry name (was SpanValidateResponse) so this
        // pre-retry diagnostic span is not conflated with the actual response
        // validation span emitted by ValidateOrThrow on the retry response.
        // Outcome tag intentionally omitted — the retry has not yet run, so
        // "reject" was misleading; the previous failure's reason code lives on
        // TagErrorType, and the retry's actual outcome is owned by the
        // subsequent ValidateResponse span.
        using var activity = AiSafetyTelemetry.ActivitySource.StartActivity(
            AiSafetyTelemetry.SpanCitationRetry,
            ActivityKind.Internal);
        activity?.SetTag(AiSafetyTelemetry.TagProviderKey, _providerId.ToString());
        activity?.SetTag(AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantNumericTraceability);
        activity?.SetTag(AiSafetyTelemetry.TagAiModel, ResolveModelTag(options));
        activity?.SetTag(AiSafetyTelemetry.TagRetryAttempt, attempt);
        activity?.SetTag(AiSafetyTelemetry.TagErrorType, failure.ReasonCode);

        AiSafetyTelemetry.CitationRetry.Add(
            1,
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagProviderKey, _providerId.ToString()),
            new KeyValuePair<string, object?>(
                AiSafetyTelemetry.TagSafetyInvariant,
                AiSafetyTelemetry.InvariantNumericTraceability));

        var callerHash = _accessor.Current?.CallerSubjectHash;
        LogCitationRetryAttempted(
            attempt,
            budget,
            _providerId,
            failure.Kind,
            failure.ReasonCode,
            failure.Category,
            failure.LengthBucket,
            callerHash);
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

        var payload = CitationResponseParser.StripCodeFence(text);

        var shape = CitationResponseParser.ParseAndValidateShape(payload, out var parsed);
        if (!shape.IsValid)
        {
            FailValidation(activity, shape);
            return;
        }

        var result = AiCitationValidator.Validate(parsed!);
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
            $"Response failed citation validation: kind={failure.Kind} reason={failure.ReasonCode}.",
            failure);
    }
}
