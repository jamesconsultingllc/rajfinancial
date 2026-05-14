using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// Source-generated <see cref="LoggerMessageAttribute"/> partials for
/// <see cref="AiToolRegistry"/>. EventId 8140 belongs to the AI safety
/// sub-range (8100–8199) reserved by <c>AiSafetyTelemetry</c> for AC8
/// (write/preview/confirm and registration invariants).
/// </summary>
internal sealed partial class AiToolRegistry
{
    /// <summary>
    /// AC8 cat 5: a structural metadata invariant in <see cref="AiToolRegistry"/>
    /// failed during startup. Always paired with a
    /// <c>ai.safety.registration_violation.count</c> increment and an
    /// <see cref="InvalidOperationException"/> throw — see
    /// <see cref="LogRegistrationViolationAndThrow"/>. Tags use the closed
    /// invariant/error-type taxonomies in <c>AiSafetyTelemetry</c> so alerts
    /// and dashboards remain stable across releases.
    /// </summary>
    [LoggerMessage(
        EventId = 8140,
        Level = LogLevel.Warning,
        Message = "AI tool registry invariant violated. safety_invariant={SafetyInvariant} error_type={ErrorType} tool_scope={ToolScope} tool_name={ToolName}")]
    private partial void LogRegistrationViolation(
        string safetyInvariant,
        string errorType,
        string toolScope,
        string toolName);
}
