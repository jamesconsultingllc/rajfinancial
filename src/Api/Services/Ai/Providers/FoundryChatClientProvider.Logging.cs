using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// Source-generated logging for <see cref="FoundryChatClientProvider"/> (EventId 8040-8049).
/// </summary>
internal sealed partial class FoundryChatClientProvider
{
    [LoggerMessage(
        EventId = 8040,
        Level = LogLevel.Information,
        Message = "Foundry chat client initialized (deployment {Model}, endpoint {BaseUrl})")]
    private partial void LogProviderInitialized(string model, string baseUrl);
}
