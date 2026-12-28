using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net.Mime;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware.Content;

namespace RajFinancial.Api.Middleware;

/// <summary>
///     Middleware-level OTel instruments shared by middleware classes.
///     Exposes wrapper methods so consumers don't take a direct dependency on
///     <see cref="Counter{T}" />, <see cref="Histogram{T}" />, and
///     <see cref="ActivitySource" /> (keeps callers under Sonar S1200).
/// </summary>
internal static class MiddlewareTelemetry
{
    internal const string SourceName = ObservabilityDomains.Middleware;

    private const string ExceptionsInstrument = "middleware.exceptions.count";
    private const string DurationInstrument = "middleware.duration.ms";
    private const string DroppedSpansInstrument = "telemetry.spans.dropped.count";
    private const string ActivitySourceTag = "activity_source";
    private const string McpRefusalsInstrument = "mcp.refusals.anonymous.count";
    private const string ReasonTag = "reason";

    // Tag keys — centralized so middleware classes never inline meaningful strings.
    internal const string MiddlewareTag = "middleware";
    internal const string MiddlewareNameTag = "middleware.name";
    internal const string CodeFunctionTag = "code.function";
    internal const string ExceptionTypeTag = "exception.type";
    internal const string HttpStatusCodeTag = "http.status_code";
    internal const string RequestContentTypeTag = "http.request.content_type";
    internal const string ResponseContentTypeTag = "http.response.content_type";
    private const string OtherContentType = "other";
    internal const string OutcomeTag = "middleware.outcome";

    // Values of OutcomeTag.
    internal const string OutcomeCancelled = "cancelled";

    // Activity (span) names.
    internal const string ActivityException = "Middleware.Exception";
    internal const string ActivityAuthorization = "Middleware.Authorization";
    internal const string ActivityContentNegotiation = "Middleware.ContentNegotiation";
    internal const string ActivityValidation = "Middleware.Validation";
    internal const string ActivityUserProfileProvisioning = "Middleware.UserProfileProvisioning";

    private static readonly ActivitySource ActivitySource = new(SourceName);
    private static readonly Meter Meter = new(SourceName);

    private static readonly Counter<long> Exceptions =
        Meter.CreateCounter<long>(ExceptionsInstrument);

    private static readonly Histogram<double> Duration =
        Meter.CreateHistogram<double>(DurationInstrument);

    private static readonly Counter<long> DroppedSpans =
        Meter.CreateCounter<long>(DroppedSpansInstrument);

    private static readonly Counter<long> McpRefusals =
        Meter.CreateCounter<long>(McpRefusalsInstrument);

    internal static Activity? StartActivity(string name) => ActivitySource.StartActivity(name);

    // Never emit caller-controlled parameters (e.g. filenames and boundaries) or unknown media types.
    internal static string? ContentTypeLabel(string? header)
    {
        if (header is null) return null;
        var type = header.AsSpan();
        var separator = type.IndexOf(';');
        if (separator >= 0) type = type[..separator];
        type = type.Trim();
        if (type.Equals(SerializationFactory.JsonContentType, StringComparison.OrdinalIgnoreCase))
            return SerializationFactory.JsonContentType;
        if (type.Equals(SerializationFactory.MemoryPackContentType, StringComparison.OrdinalIgnoreCase))
            return SerializationFactory.MemoryPackContentType;
        if (type.Equals(MediaTypeNames.Multipart.FormData, StringComparison.OrdinalIgnoreCase))
            return MediaTypeNames.Multipart.FormData;
        return OtherContentType;
    }

    // Uses TagList (struct) to avoid per-call KeyValuePair array allocation on the hot path.
    /// <summary>
    ///     Counts one exception. <paramref name="statusCode"/> is the status sent, tagged only when
    ///     given: a non-HTTP invocation (queue, timer) has none, and it is not known when the host
    ///     answers a rethrown exception. <paramref name="outcome"/> (an
    ///     <see cref="OutcomeTag"/> value such as <see cref="OutcomeCancelled"/>) is tagged only when
    ///     given, so an error count can leave cancelled invocations out.
    /// </summary>
    internal static void RecordException(
        string middlewareName, string? exceptionType, int? statusCode, string? outcome = null)
    {
        var tags = new TagList
        {
            { MiddlewareTag, middlewareName },
            { ExceptionTypeTag, exceptionType },
        };
        if (statusCode is { } status)
            tags.Add(HttpStatusCodeTag, status);
        if (outcome is not null)
            tags.Add(OutcomeTag, outcome);
        Exceptions.Add(1, tags);
    }

    /// <summary>Counts a span that was held back from export.</summary>
    internal static void RecordDroppedSpan(string activitySource) =>
        DroppedSpans.Add(1, new TagList { { ActivitySourceTag, activitySource } });

    /// <summary>Counts an MCP request refused before its token was verified, by its fixed reason.</summary>
    internal static void RecordAnonymousMcpRefusal(string reason) =>
        McpRefusals.Add(1, new TagList { { ReasonTag, reason } });

    internal static void RecordDuration(string middlewareName, double elapsedMs)
    {
        var tags = new TagList { { MiddlewareTag, middlewareName } };
        Duration.Record(elapsedMs, tags);
    }
}
