using System.Diagnostics;
using OpenTelemetry;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Removes provider-chosen tool call IDs, and exception text from spans this application does not write itself (AB#1320): library
///     instrumentation, and the <c>execute_tool</c> span of Microsoft.Extensions.AI, which puts a
///     tool's exception message in its status.
/// </summary>
/// <remarks>
///     This application's own spans set only fixed descriptions and type names. It has to be added
///     before the exporters, which read the span after it.
/// </remarks>
internal sealed class SpanTextRedactionProcessor : BaseProcessor<Activity>
{
    private const string ERROR_TYPE_TAG = "error.type";
    private const string EXCEPTION_MESSAGE_TAG = "exception.message";
    private const string TOOL_CALL_ID_TAG = "gen_ai.tool.call.id";
    private const string OPERATION_TAG = "gen_ai.operation.name";
    private const string TOOL_OPERATION = "execute_tool";

    public override void OnEnd(Activity data)
    {
        data.SetTag(EXCEPTION_MESSAGE_TAG, null);
        // Chosen by the provider or its model, so it is their text, not an ID of ours.
        data.SetTag(TOOL_CALL_ID_TAG, null);

        if (data.StatusDescription is not null && !IsOwnText(data))
            data.SetStatus(data.Status, data.GetTagItem(ERROR_TYPE_TAG)?.ToString());
    }

    private static bool IsOwnText(Activity span) =>
        span.Source.Name.StartsWith("RajFinancial.", StringComparison.Ordinal)
        && !Equals(span.GetTagItem(OPERATION_TAG), TOOL_OPERATION);
}
