using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Source-generated logging for <see cref="ConfirmationTokenIssuer"/>. EventIds in the
/// AI safety sub-range 8100–8199 (parent AI domain 8000–8999).
/// </summary>
internal sealed partial class ConfirmationTokenIssuer
{
    [LoggerMessage(
        EventId = 8118,
        Level = LogLevel.Information,
        Message = "AI confirmation token issued for tool {ToolName} (scope={ToolScope}) caller={CallerSubjectHash} payloadHash={PayloadHash}")]
    private partial void LogConfirmTokenIssued(
        string toolName,
        string toolScope,
        string callerSubjectHash,
        string payloadHash);
}
