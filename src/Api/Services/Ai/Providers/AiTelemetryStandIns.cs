using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Providers;

// What the OpenTelemetry client is shown in place of a request and a provider's answer (AB#1215).
// It tags spans and metrics with whatever text it finds, so these hold only the configured model
// name, a fixed set of finish reasons and numbers. Each keeps the original for the other side.

internal sealed class TelemetryChatOptions : ChatOptions
{
    internal TelemetryChatOptions(ChatOptions? original, string model)
    {
        Original = original;
        ModelId = model;
        Temperature = original?.Temperature;
        TopP = original?.TopP;
        TopK = original?.TopK;
        MaxOutputTokens = original?.MaxOutputTokens;
        FrequencyPenalty = original?.FrequencyPenalty;
        PresencePenalty = original?.PresencePenalty;
        Seed = original?.Seed;
        ResponseFormat = original?.ResponseFormat switch
        {
            ChatResponseFormatJson => ChatResponseFormat.Json,
            ChatResponseFormatText => ChatResponseFormat.Text,
            _ => null,
        };
    }

    internal ChatOptions? Original { get; }
}

internal sealed class TelemetryChatResponse : ChatResponse
{
    internal TelemetryChatResponse(ChatResponse original, string model)
    {
        Original = original;
        ModelId = model;
        FinishReason = TelemetryValues.Known(original.FinishReason);
        Usage = original.Usage is null ? null : TelemetryValues.Counts(original.Usage);
    }

    internal ChatResponse Original { get; }
}

internal sealed class TelemetryChatResponseUpdate : ChatResponseUpdate
{
    internal TelemetryChatResponseUpdate(ChatResponseUpdate original, string model)
    {
        Original = original;
        ModelId = model;
        FinishReason = TelemetryValues.Known(original.FinishReason);
        Contents = [.. original.Contents.OfType<UsageContent>()
            .Select(usage => new UsageContent(TelemetryValues.Counts(usage.Details)))];
    }

    internal ChatResponseUpdate Original { get; }
}

internal static class TelemetryValues
{
    private static readonly ChatFinishReason Other = new("other");

    internal static ChatFinishReason? Known(ChatFinishReason? reason)
    {
        if (reason is not { } value)
            return null;

        return value == ChatFinishReason.Stop || value == ChatFinishReason.Length
            || value == ChatFinishReason.ToolCalls || value == ChatFinishReason.ContentFilter
                ? value
                : Other;
    }

    internal static UsageDetails Counts(UsageDetails usage) => new()
    {
        InputTokenCount = usage.InputTokenCount,
        OutputTokenCount = usage.OutputTokenCount,
        TotalTokenCount = usage.TotalTokenCount,
        CachedInputTokenCount = usage.CachedInputTokenCount,
        ReasoningTokenCount = usage.ReasoningTokenCount,
    };
}
