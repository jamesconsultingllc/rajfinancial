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
//   - A cancellation of the invocation itself is neither recorded nor flagged
//     as an error. Layers that hold the invocation's token pass whether it was
//     cancelled; any other OperationCanceledException (an HttpClient timeout, an
//     internal token) is then a server error. Layers that cannot tell treat
//     every OperationCanceledException as a cancellation (ADR 0003, amended).
// ============================================================================

using System.Diagnostics;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Observability;

internal static class ActivityExceptionExtensions
{
    /// <summary>
    ///     Records <paramref name="ex" /> on <paramref name="activity" />
    ///     following W3C/OTel HTTP span conventions, treating every
    ///     <see cref="OperationCanceledException" /> as a cancellation.
    /// </summary>
    /// <remarks>
    ///     For layers that do not hold the invocation's token. A layer that does
    ///     (<c>ExceptionMiddleware</c>) uses the overload that takes
    ///     <c>invocationCancelled</c>.
    /// </remarks>
    public static void RecordExceptionOutcome(this Activity activity, Exception ex) =>
        activity.RecordExceptionOutcome(ex, invocationCancelled: true);

    /// <summary>
    ///     Records <paramref name="ex" /> on <paramref name="activity" />
    ///     following W3C/OTel HTTP span conventions.
    /// </summary>
    /// <param name="activity">The span to record on.</param>
    /// <param name="ex">The exception.</param>
    /// <param name="invocationCancelled">
    ///     Whether the invocation's own token was cancelled. Only then is an
    ///     <see cref="OperationCanceledException" /> a cancellation that is left
    ///     off the span; otherwise it is recorded as a server error.
    /// </param>
    public static void RecordExceptionOutcome(this Activity activity, Exception ex, bool invocationCancelled)
    {
        if (ex is OperationCanceledException && invocationCancelled)
            return;

        activity.AddException(ex);

        if (ExceptionClassification.IsHandledClientException(ex))
            return;

        activity.SetStatus(ActivityStatusCode.Error);
    }
}
