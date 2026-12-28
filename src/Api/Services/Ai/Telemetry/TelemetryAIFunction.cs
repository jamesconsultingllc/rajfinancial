using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RajFinancial.Api.Services.Ai.Telemetry;

/// <summary>
/// <see cref="AIFunction"/> decorator that emits per-invocation activity + counters +
/// histograms on the central <see cref="AiToolTelemetry"/> instruments and applies
/// <see cref="IAiTelemetryRedactor"/> to argument values before recording them as
/// activity event tags.
/// </summary>
/// <remarks>
/// <para>
/// The decorator is independent of the chat-client middleware order. The
/// <c>UseFunctionInvocation</c> middleware will eventually call
/// <see cref="InvokeAsync"/> on this instance, at which point we own the timing,
/// outcome, and redacted-preview emission — regardless of whether the surrounding
/// chat-client pipeline wraps OTel inside or outside the function-invocation loop.
/// </para>
/// <para>
/// All non-invocation members (Name, Description, JsonSchema, etc.) forward to the inner
/// instance — the model and tool-call middleware see exactly the same metadata as if
/// the decorator weren't there.
/// </para>
/// </remarks>
internal sealed class TelemetryAIFunction : AIFunction
{
    private readonly AIFunction _inner;
    private readonly IAiTelemetryRedactor _redactor;
    private readonly string _scope;
    private readonly ILogger _logger;

    internal TelemetryAIFunction(AIFunction inner, IAiTelemetryRedactor redactor, string scope,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        _inner = inner;
        _redactor = redactor;
        _scope = scope;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The wrapped tool. Exposed for tests + diagnostics; not part of the public surface.</summary>
    internal AIFunction Inner => _inner;

    /// <summary>Domain scope this tool was registered under.</summary>
    internal string Scope => _scope;

    public override string Name => _inner.Name;

    public override string Description => _inner.Description;

    public override JsonElement JsonSchema => _inner.JsonSchema;

    public override JsonElement? ReturnJsonSchema => _inner.ReturnJsonSchema;

    public override JsonSerializerOptions JsonSerializerOptions => _inner.JsonSerializerOptions;

    public override MethodInfo? UnderlyingMethod => _inner.UnderlyingMethod;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _inner.AdditionalProperties;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        using var span = AiTelemetrySources.StartSpan(_logger, AiToolTelemetry.SpanName, out var activity);

        if (activity is not null)
        {
            activity.SetTag(AiToolTelemetry.TagToolName, _inner.Name);
            activity.SetTag(AiToolTelemetry.TagToolScope, _scope);
            EmitRedactedArgumentEvent(activity, arguments);
        }

        var stopwatch = Stopwatch.StartNew();
#pragma warning disable S1854 // EVERY assignment to `outcome`/`errorType` in this try/catch is read by the finally block (lines 129, 137-140). Sonar's flow analysis cannot see across the try/catch ↔ finally boundary in the presence of `throw` in the catch arms, so it reports each assignment as dead even though the finally consumes it. The scope must span the whole try/catch because the same root cause produces a warning at every assignment site.
        string outcome = AiToolTelemetry.OutcomeError;
        string? errorType = null;

        try
        {
            var result = await _inner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
            outcome = AiToolTelemetry.OutcomeSuccess;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = AiToolTelemetry.OutcomeCancelled;
            errorType = nameof(OperationCanceledException);
            throw;
        }
        catch (Exception ex)
        {
            errorType = ex.GetType().Name;
            // Don't pass ex.Message anywhere telemetry might export it: tool exceptions
            // commonly include argument values (e.g., "merchant 'walmart' not allowed")
            // which would bypass our argument redaction. Activity.AddException(ex) writes
            // the raw message to the standard `exception.message` tag, so we deliberately
            // do NOT call it. Instead we emit a sanitized custom event with only the
            // exception type and tool metadata.
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            activity?.AddEvent(new ActivityEvent(
                AiToolTelemetry.EventToolException,
                tags: new ActivityTagsCollection
                {
                    [AiToolTelemetry.TagErrorType] = ex.GetType().FullName,
                    [AiToolTelemetry.TagToolName] = _inner.Name,
                    [AiToolTelemetry.TagToolScope] = _scope,
                }));
            throw;
        }
#pragma warning restore S1854
        finally
        {
            stopwatch.Stop();

            // TagList is a struct — avoids per-call KeyValuePair[] allocation on the hot path.
            var tags = new TagList
            {
                { AiToolTelemetry.TagToolName, _inner.Name },
                { AiToolTelemetry.TagToolScope, _scope },
                { AiToolTelemetry.TagToolOutcome, outcome },
            };

            AiTelemetrySources.Emit(_logger, () => AiToolTelemetry.ToolInvocations?.Add(1, tags));
            AiTelemetrySources.Emit(_logger,
                () => AiToolTelemetry.ToolDurationMs?.Record(stopwatch.Elapsed.TotalMilliseconds, tags));

            if (activity is not null)
            {
                activity.SetTag(AiToolTelemetry.TagToolOutcome, outcome);
                if (errorType is not null)
                {
                    activity.SetTag(AiToolTelemetry.TagErrorType, errorType);
                }
            }
        }
    }

    private const string UNDECLARED_COUNT_TAG = "tool.arguments.undeclared_count";

    private void EmitRedactedArgumentEvent(Activity activity, AIFunctionArguments arguments)
    {
        // The model chooses the argument names, so only those the tool declares become tag keys.
        var declared = _inner.JsonSchema.ValueKind == JsonValueKind.Object
            && _inner.JsonSchema.TryGetProperty("properties", out var properties)
            && properties.ValueKind == JsonValueKind.Object
                ? properties.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal)
                : [];
        var tags = new ActivityTagsCollection();
        var undeclared = 0;
        foreach (var kvp in arguments)
        {
            if (declared.Contains(kvp.Key))
                tags[kvp.Key] = _redactor.Redact(_inner.Name, kvp.Key, kvp.Value);
            else
                undeclared++;
        }

        if (undeclared > 0)
            tags[UNDECLARED_COUNT_TAG] = undeclared;

        activity.AddEvent(new ActivityEvent(AiToolTelemetry.EventArgsRedacted, tags: tags));
    }
}
