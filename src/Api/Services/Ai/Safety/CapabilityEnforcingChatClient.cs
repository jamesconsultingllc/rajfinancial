using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Delegating <see cref="IChatClient"/> decorator that enforces the
/// (provider, model) structured-output capability matrix at the chat client
/// boundary (B2 AB#649 AC2). When the request carries any
/// <see cref="ChatOptions.Tools"/> AND the resolved capability is
/// <see cref="AiStructuredOutputMode.UnavailableForToolCalling"/>, the call is
/// rejected with <see cref="AiSafetyInvariantViolationException"/> (mapped to
/// HTTP 422 with error code
/// <see cref="AiSafetyErrorCodes.ProviderLacksStructuredOutput"/> by
/// <c>ExceptionMiddleware</c>) before reaching the provider — preventing
/// tool-call attempts against models that cannot guarantee structured output.
/// </summary>
/// <remarks>
/// <para>
/// <b>Composition order (load-bearing):</b> registered via
/// <see cref="ChatClientBuilder.Use(Func{IChatClient, IChatClient})"/> BEFORE
/// <c>UseFunctionInvocation()</c>. <see cref="ChatClientBuilder.Build()"/>
/// instantiates handlers in reverse registration order, so first-registered =
/// outermost. This decorator must run before
/// <c>FunctionInvokingChatClient</c> so an invalid-capability request is
/// rejected before any local tool invocation begins.
/// </para>
/// <para>
/// <b>Unconditional install:</b> the decorator is installed on every
/// <c>ChatClientFactory.GetClient(...)</c> result regardless of whether the
/// tool registry is empty. Gating on <c>!_toolRegistry.IsEmpty</c> would let
/// a caller bypass AC2 by passing <see cref="ChatOptions.Tools"/> directly
/// even with an empty registry. The decorator's per-call cost when
/// <c>Tools</c> is null/empty is a single null/count check.
/// </para>
/// <para>
/// <b>Streaming:</b> the override is intentionally a synchronous wrapper
/// (NOT <c>async IAsyncEnumerable</c>) so the capability check throws
/// eagerly on call instead of being deferred to the first
/// <c>MoveNextAsync()</c>. Async iterator semantics would mask
/// pre-flight rejections behind enumerator construction, breaking the
/// fail-closed contract.
/// </para>
/// <para>
/// <b>Model resolution:</b> <see cref="ChatOptions.ModelId"/> is often null
/// at the decorator boundary because Anthropic's adapter sets it via
/// <c>.ConfigureOptions</c> AFTER this decorator runs. The
/// <see cref="_configuredDefaultModel"/> fallback (taken from
/// <c>AiProviderOptions.Model</c> at construction) keeps capability lookup
/// deterministic. Constructor guards
/// <see cref="_configuredDefaultModel"/> with
/// <see cref="ArgumentException.ThrowIfNullOrWhiteSpace(string?, string?)"/>
/// so misconfiguration surfaces at <c>GetClient()</c> (cache-miss path)
/// rather than at the first request.
/// </para>
/// <para>
/// <b>Telemetry:</b> on rejection emits
/// <see cref="AiSafetyTelemetry.ProviderCapabilityRejected"/> with
/// <see cref="AiSafetyTelemetry.TagProviderKey"/> and
/// <see cref="AiSafetyTelemetry.TagCapabilityMode"/>; also increments
/// <see cref="AiSafetyTelemetry.BypassAttempt"/> tagged with
/// <see cref="AiSafetyTelemetry.InvariantProviderCapability"/>. EventId
/// <c>8102</c> reserved for the rejection log entry. Per AGENTS.md telemetry
/// hygiene: high-cardinality dimensions (model name) live on
/// <see cref="Activity"/> tags only, never on metric tags.
/// </para>
/// </remarks>
internal sealed partial class CapabilityEnforcingChatClient : DelegatingChatClient
{
    private readonly AiProviderId _providerId;
    private readonly IAiProviderCapabilities _capabilities;
    private readonly string _configuredDefaultModel;
    private readonly ILogger<CapabilityEnforcingChatClient> _logger;

    public CapabilityEnforcingChatClient(
        IChatClient inner,
        AiProviderId providerId,
        IAiProviderCapabilities capabilities,
        string configuredDefaultModel,
        ILogger<CapabilityEnforcingChatClient> logger)
        : base(inner)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuredDefaultModel);
        ArgumentNullException.ThrowIfNull(logger);

        _providerId = providerId;
        _capabilities = capabilities;
        _configuredDefaultModel = configuredDefaultModel;
        _logger = logger;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        EnforceCapability(options);
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        EnforceCapability(options);
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    private void EnforceCapability(ChatOptions? options)
    {
        // Defense-in-depth: gate on Tools.Count > 0 regardless of ToolMode.
        // An UnavailableForToolCalling provider cannot honor any tool definition
        // even with ChatToolMode.None, so the presence of tool definitions is
        // what we reject on, not the mode flag.
        if (options?.Tools is null || options.Tools.Count == 0)
        {
            return;
        }

        var model = !string.IsNullOrWhiteSpace(options.ModelId)
            ? options.ModelId
            : _configuredDefaultModel;

        // Dedicated short-lived activity per AGENTS.md observability rules so
        // the gate decision is always visible in traces (Activity.Current may
        // be null when the chat client is invoked outside an HTTP request,
        // e.g., from a background timer). Tags use the low-cardinality closed
        // set documented in AiSafetyTelemetry's remarks; ai.model stays on
        // span tags only (high-cardinality, never a metric label).
        using var activity = AiSafetyTelemetry.ActivitySource.StartActivity(
            AiSafetyTelemetry.SpanCapabilityCheck,
            ActivityKind.Internal);
        activity?.SetTag(AiSafetyTelemetry.TagProviderKey, _providerId.ToString());
        activity?.SetTag("ai.model", model);

        var mode = _capabilities.GetStructuredOutputMode(_providerId, model);
        activity?.SetTag(AiSafetyTelemetry.TagCapabilityMode, mode.ToString());

        if (mode != AiStructuredOutputMode.UnavailableForToolCalling)
        {
            activity?.SetTag(AiSafetyTelemetry.TagOutcome, AiSafetyTelemetry.OutcomeAllow);
            return;
        }

        activity?.SetTag(AiSafetyTelemetry.TagOutcome, AiSafetyTelemetry.OutcomeReject);

        AiSafetyTelemetry.ProviderCapabilityRejected?.Add(
            1,
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagProviderKey, _providerId.ToString()),
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagCapabilityMode, mode.ToString()));

        AiSafetyTelemetry.BypassAttempt?.Add(
            1,
            new KeyValuePair<string, object?>(
                AiSafetyTelemetry.TagSafetyInvariant,
                AiSafetyTelemetry.InvariantProviderCapability),
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagProviderKey, _providerId.ToString()));

        LogProviderCapabilityRejected(_providerId, model, mode.ToString(), options.Tools.Count);

        // The provider, model and mode are in the log entry above; the 422 body gets fixed text.
        // Operators fix it with a model whose ProviderCapabilities row is
        // SchemaBoundStructuredOutput or JsonModeWithValidationRetry.
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.ProviderLacksStructuredOutput,
            AiSafetyClientMessages.ProviderLacksStructuredOutput);
    }
}
