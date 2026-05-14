using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Source-generated logging for <see cref="SafetyAIFunction"/>. EventIds in the
/// AI safety sub-range 8100–8199 (parent AI domain 8000–8999).
/// </summary>
internal sealed partial class SafetyAIFunction
{
    [LoggerMessage(
        EventId = 8103,
        Level = LogLevel.Warning,
        Message = "AI tool {ToolName} (scope={ToolScope}, requirement={EntityScope}) rejected for caller {CallerSubjectHash}: {Reason}")]
    private partial void LogEntityScopeViolation(
        string toolName,
        string toolScope,
        string entityScope,
        string callerSubjectHash,
        string reason);
}
