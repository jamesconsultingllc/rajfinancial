// ============================================================================
// RAJ Financial - Activity Exception Extensions
// ============================================================================
// Helper for recording exceptions on OpenTelemetry activities with correct
// status classification per W3C/OTel HTTP semantic conventions:
//   - 4xx handled client errors (validation, not-found, auth, business-rule,
//     optimistic-concurrency) are recorded as exception events but do NOT
//     mark the span as Error, because they are intentional outcomes mapped
//     to HTTP responses by ExceptionMiddleware, not server failures.
//   - 5xx-class / unexpected exceptions mark the span as Error and record
//     the exception event so traces surface in error-rate telemetry.
//   - A cancellation by the caller is neither recorded nor flagged as an error.
//     Layers that pass the caller's token get any other OperationCanceledException
//     (an HttpClient timeout, an internal token) recorded as a server error.
//     Without a token every OperationCanceledException counts as a cancellation
//     (ADR 0003, amended).
// ============================================================================

using System.Diagnostics;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Observability;

internal static class ActivityExceptionExtensions
{
    private const string EXCEPTION_EVENT = "exception";
    private const string ERROR_RESPONSE_NOT_SENT = "The error response was not sent as intended.";

    /// <summary>
    ///     Records <paramref name="ex" /> on <paramref name="activity" />
    ///     following W3C/OTel HTTP span conventions.
    /// </summary>
    /// <param name="activity">The span for the failing operation.</param>
    /// <param name="ex">The exception used to classify the outcome.</param>
    /// <param name="redactDetails">Record only the type when messages or stack traces may contain request data.</param>
    /// <param name="callerToken">
    ///     The token whose cancellation means the caller gave up (for <c>ExceptionMiddleware</c>, the
    ///     invocation's). When supplied, an <see cref="OperationCanceledException" /> is left off the
    ///     span only if this token is cancelled; otherwise it is a timeout and is recorded as a server
    ///     error. When omitted, every <see cref="OperationCanceledException" /> is left off the span.
    /// </param>
    public static void RecordExceptionOutcome(this Activity activity, Exception ex,
        bool redactDetails = false, CancellationToken? callerToken = null)
    {
        if (ex is OperationCanceledException && callerToken?.IsCancellationRequested != false)
            return;

        if (redactDetails)
        {
            activity.AddRedactedException(ex);
        }
        else
        {
            activity.AddException(ex);
        }

        if (ExceptionClassification.IsHandledClientException(ex))
            return;

        activity.SetStatus(ActivityStatusCode.Error, redactDetails ? ex.GetType().Name : null);
    }

    /// <summary>
    ///     Marks <paramref name="activity" /> as an error because the client did not get the error
    ///     response chosen for an exception, whatever that exception was. Unlike
    ///     <see cref="RecordExceptionOutcome" /> it classifies nothing: a cancelled or rejected write
    ///     is still a response that was not delivered.
    /// </summary>
    /// <param name="activity">The invocation's span.</param>
    /// <param name="writeFailure">
    ///     Why the response was not written, recorded by type only: its message and stack trace can
    ///     carry response or connection detail. Null when no write was attempted.
    /// </param>
    public static void RecordErrorResponseFailure(this Activity activity, Exception? writeFailure)
    {
        if (writeFailure is not null)
            activity.AddRedactedException(writeFailure);

        activity.SetStatus(ActivityStatusCode.Error, ERROR_RESPONSE_NOT_SENT);
    }

    private static void AddRedactedException(this Activity activity, Exception ex) =>
        activity.AddEvent(new ActivityEvent(EXCEPTION_EVENT, tags: new ActivityTagsCollection
        {
            [MiddlewareTelemetry.ExceptionTypeTag] = ex.GetType().FullName,
        }));
}
