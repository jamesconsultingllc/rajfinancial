using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// Source-generated logging for <see cref="OllamaChatClientProvider"/> (EventId 8030-8039).
/// </summary>
internal sealed partial class OllamaChatClientProvider
{
    [LoggerMessage(
        EventId = 8030,
        Level = LogLevel.Information,
        Message = "Ollama chat client initialized (model {Model}, baseUrl {BaseUrl})")]
    private partial void LogProviderInitialized(string model, string baseUrl);
}
