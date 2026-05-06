using Microsoft.Extensions.Logging;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Source-generated logging for <see cref="CapabilityEnforcingChatClient"/>.
/// EventId 8102 reserved for B2 AC2 (provider capability rejection).
/// </summary>
internal sealed partial class CapabilityEnforcingChatClient
{
    [LoggerMessage(
        EventId = 8102,
        Level = LogLevel.Warning,
        Message = "AI provider capability rejected tool-calling request: provider={ProviderId} model={Model} mode={CapabilityMode} toolCount={ToolCount}")]
    private partial void LogProviderCapabilityRejected(
        AiProviderId providerId,
        string model,
        string capabilityMode,
        int toolCount);
}
