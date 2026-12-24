using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Per-request telemetry primitives for <c>POST /api/ai/ask/multimodal</c>. Re-exposes
/// (NOT re-declares) <see cref="AiTelemetrySources.ActivitySource"/> and
/// <see cref="AiTelemetrySources.Meter"/> per the codebase convention — a single
/// <c>RajFinancial.Api.Ai</c> Meter/Source instance is owned by
/// <see cref="AiTelemetrySources"/> and aliased here so callers don't import the
/// Telemetry namespace directly. (AB#688)
/// </summary>
internal sealed partial class AiAskMultimodalTelemetry(ILogger<AiMultimodalAskService> logger)
{
    internal const string SpanName = "Ai.Ask.Multimodal";

    internal const string Parsing = "parsing";
    internal const string RejectionResponse = "rejection_response";
    internal const string AnswerResponse = "answer_response";
    internal const string Routing = "routing";
    internal const string ClientResolution = "client_resolution";
    internal const string RequestPreparation = "request_preparation";
    internal const string ChatPipeline = "chat_pipeline";
    internal const string ResponseProcessing = "response_processing";

    // Per invocation, independent of whether a trace is sampled.
    internal string Stage { get; set; } = Routing;

    internal const string TagCapabilityProfile = "ai.capability_profile";
    internal const string TagAttachmentCount = "ai.attachment.count";
    internal const string TagAttachmentKinds = "ai.attachment.kinds";
    internal const string ImageKind = "image";
    internal const string TagOutcome = "ai.ask.multimodal.outcome";

    internal const string OutcomeSuccess = "success";
    internal const string OutcomeRejected = "rejected";

    internal const string TagErrorCode = "ai.ask.multimodal.error_code";
    internal const string TagFailureStage = "ai.ask.multimodal.failure_stage";

    internal static ActivitySource? ActivitySource => AiTelemetrySources.ActivitySource;
    private static Meter Meter => AiTelemetrySources.Meter;

    // Pull rather than push: a broken synchronous listener must not be called recursively.
    private static long diagnosticFailures;
    internal static readonly ObservableCounter<long>? DiagnosticFailures = Publish(() =>
        Meter.CreateObservableCounter<long>("ai.ask.multimodal.diagnostic.failures.count",
            () => Interlocked.Read(ref diagnosticFailures)));

    // InstrumentPublished runs synchronously. A failed publication must not poison the type initializer.
    private static T? Publish<T>(Func<T> create) where T : Instrument
    {
        T? instrument = null;
        Observe(() => instrument = create());
        return instrument;
    }

    internal static void Observe(Action emit, bool sinkWriteFailuresOnly = false)
    {
        try
        {
            emit();
        }
        catch (Exception error) when (sinkWriteFailuresOnly ? IsSinkWriteFailure(error) : error is not OutOfMemoryException)
        {
            // Diagnostics are best-effort: never let an observer replace an outcome already decided or written.
            // Count only; never log, retry or rethrow observer data.
            Interlocked.Increment(ref diagnosticFailures);
        }
    }

    // LoggerFactory aggregates provider exceptions, possibly nested. Walk them directly: Flatten() drops empty
    // branches and reads Message. An empty or non-write branch is a mixed failure and must still propagate.
    private static bool IsSinkWriteFailure(Exception error) => error is AggregateException aggregate
        ? aggregate.InnerExceptions is { Count: > 0 } inner && inner.All(IsSinkWriteFailure)
        : IsWriteFailure(error);

    private static bool IsWriteFailure(Exception error) => error is IOException or UnauthorizedAccessException;

    internal static Activity? StartActivity(int attachmentCount)
    {
        // Defer enrichment of this span until success, without changing child or ancestor spans.
        using var scope = AmbientRequestContext.Push(AmbientRequestContextValue.Empty);
        Activity? activity = null;
        try
        {
            // Own the span before Start invokes synchronous listeners, even if a sink fails.
            Observe(() =>
            {
                activity = ActivitySource?.CreateActivity(SpanName, ActivityKind.Internal);
                activity?.Start();
            });
            activity?.SetTag(TagAttachmentCount, attachmentCount);
            return activity;
        }
        catch
        {
            StopActivity(activity);
            throw;
        }
    }

    internal static void StopActivity(Activity? activity)
    {
        if (activity is null) return;
        try
        {
            Observe(activity.Dispose);
        }
        finally
        {
            // A throwing stop listener can interrupt Activity's restoration of its parent. Restoring raises
            // Activity.CurrentChanged, another observer that must not replace the decided outcome.
            Observe(() =>
            {
                if (Activity.Current == activity) Activity.Current = activity.Parent;
            });
        }
    }

    internal void RecordFailure(Activity? activity, Exception exception, CancellationToken callerToken)
    {
        // Provider exception messages can include request content.
        var errorType = exception.GetType().FullName;
        activity?.SetTag(TagOutcome, OutcomeRejected);
        activity?.SetTag(TagFailureStage, Stage);
        activity?.SetTag(AiSafetyTelemetry.TagErrorType, errorType);
        activity?.RecordExceptionOutcome(exception, redactDetails: true, callerToken: callerToken);
        // The function already logs delivery failures, even when this span is not sampled.
        if (Stage != AnswerResponse && !ExceptionClassification.IsHandledClientException(exception))
            LogAskFailed(Stage, errorType);
    }

    [LoggerMessage(EventId = 8244, Level = LogLevel.Error,
        Message = "AI multimodal ask failed at {FailureKind} (errorType={ErrorType}).")]
    private partial void LogAskFailed(string failureKind, string? errorType);

    internal static void CompleteActivity(Activity? activity)
    {
        if (activity is not null) CrossCuttingActivityEnricher.EnrichActivity(activity);
    }

    internal static void RecordSuccess(IReadOnlyCollection<AiMultimodalAttachment> attachments)
    {
        var tags = new TagList
        {
            { TagOutcome, OutcomeSuccess },
            { TagCapabilityProfile, AttachmentVisionRoutingPredicate.ProfileForCount(attachments.Count).ToString() },
            { TagAttachmentCount, attachments.Count },
            { TagAttachmentKinds, AiMultimodalAskService.ClassifyKinds(attachments) },
        };
        Requests?.Add(1, tags);
    }

    /// <summary>
    /// Per-request terminal-outcome counter, scoped to requests that pass
    /// authentication and authorization. Always tagged with <see cref="TagOutcome"/>.
    /// Success increments add <see cref="TagCapabilityProfile"/>,
    /// <see cref="TagAttachmentCount"/>, and <see cref="TagAttachmentKinds"/>;
    /// rejected increments add <see cref="TagErrorCode"/> (covering parser
    /// rejections, downstream failures and function response write failures).
    /// The function counts success after writing the answer. A typed refusal is
    /// counted when thrown; delivery of the error belongs to ExceptionMiddleware.
    /// <para>
    /// NOT counted here: 401 (Authentication) and 403 (Authorization) — those
    /// are short-circuited by <c>AuthorizationMiddleware</c> via
    /// <c>[RequireRole]</c> before the function runs and are tracked by
    /// <c>AuthTelemetry</c>'s own counters. Rate-limit rejections (429) are
    /// emitted by <c>RateLimitingMiddleware</c>'s counter and are also not
    /// double-counted here.
    /// </para>
    /// </summary>
    internal static readonly Counter<long>? Requests = Publish(() => Meter.CreateCounter<long>(
        "ai.ask.multimodal.requests.count",
        description: "Multimodal Ask requests. Always tagged with outcome; success adds capability_profile/attachment.count/attachment.kinds, rejected adds error_code."));
}
