using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Source-generated logging for <see cref="AiConfirmFunction"/>. EventIds
/// 8120–8139 within the AI safety sub-range 8100–8199 (parent AI domain
/// 8000–8999). Placeholders are restricted to the closed allow-list
/// enforced by <c>AiSafetyArchitectureTests.AllowedPlaceholders</c>.
/// </summary>
internal sealed partial class AiConfirmFunction
{
    [LoggerMessage(
        EventId = 8120,
        Level = LogLevel.Information,
        Message = "Confirm token Granted for tool {ToolName} (scope={ToolScope}, caller={CallerSubjectHash})")]
    private partial void LogGranted(string toolName, string toolScope, string callerSubjectHash);

    [LoggerMessage(
        EventId = 8121,
        Level = LogLevel.Information,
        Message = "Confirm token AlreadyCompleted for tool {ToolName} — returning cached payload")]
    private partial void LogAlreadyCompleted(string toolName);

    [LoggerMessage(
        EventId = 8122,
        Level = LogLevel.Warning,
        Message = "Confirm token claim rejected {Outcome} for tool {ToolName} (caller={CallerSubjectHash}, payloadHashLength={PayloadHashLength})")]
    private partial void LogClaimRejected(string outcome, string toolName, string callerSubjectHash, int payloadHashLength);

    [LoggerMessage(
        EventId = 8123,
        Level = LogLevel.Warning,
        Message = "Confirm token Expired for tool {ToolName} (caller={CallerSubjectHash})")]
    private partial void LogExpired(string toolName, string callerSubjectHash);

    [LoggerMessage(
        EventId = 8124,
        Level = LogLevel.Warning,
        Message = "Confirm token InFlight for tool {ToolName} (caller={CallerSubjectHash})")]
    private partial void LogInFlight(string toolName, string callerSubjectHash);

    [LoggerMessage(
        EventId = 8125,
        Level = LogLevel.Error,
        Message = "Confirm token ExecutionIncomplete for tool {ToolName} — previous attempt's outcome is unknown")]
    private partial void LogExecutionIncomplete(string toolName);

    [LoggerMessage(
        EventId = 8126,
        Level = LogLevel.Warning,
        Message = "Confirm token Granted but entity-scope re-check failed for tool {ToolName} (boundEntityId={EntityId}, reason={Reason})")]
    private partial void LogEntityRecheckFailed(string toolName, string entityId, string reason);

    [LoggerMessage(
        EventId = 8127,
        Level = LogLevel.Error,
        Message = "Confirm token AbandonAsync failed for tool {ToolName}; row will time out via TTL ({ExceptionType})")]
    private partial void LogAbandonFailed(Exception ex, string toolName, string exceptionType);

    [LoggerMessage(
        EventId = 8128,
        Level = LogLevel.Warning,
        Message = "Confirm tool {ToolName} invoked with missing or empty argument {ArgName}")]
    private partial void LogMissingArgument(string toolName, string argName);

    [LoggerMessage(
        EventId = 8129,
        Level = LogLevel.Error,
        Message = "Confirm token CompleteAsync failed for tool {ToolName}; inner write applied but row stays InFlight until TTL cleanup ({ExceptionType})")]
    private partial void LogCompleteFailed(Exception ex, string toolName, string exceptionType);

    [LoggerMessage(
        EventId = 8130,
        Level = LogLevel.Warning,
        Message = "Confirm tool {ToolName} rejected: token issued for partner WritePreview {ExpectedPreviewToolName} but bound to {ActualPreviewToolName}")]
    private partial void LogToolBindingMismatch(string toolName, string expectedPreviewToolName, string actualPreviewToolName);

    [LoggerMessage(
        EventId = 8131,
        Level = LogLevel.Warning,
        Message = "Confirm tool {ToolName} rejected: malformed payload_hash argument (length={PayloadHashLength}, expected 64 lowercase hex chars)")]
    private partial void LogMalformedPayloadHash(string toolName, int payloadHashLength);

    [LoggerMessage(
        EventId = 8132,
        Level = LogLevel.Warning,
        Message = "Confirm tool {ToolName} rejected: model-presented payload_hash does not match server-recomputed hash (presentedLength={PresentedHashLength}, computedLength={ComputedHashLength})")]
    private partial void LogPayloadHashRecomputeMismatch(string toolName, int presentedHashLength, int computedHashLength);

    [LoggerMessage(
        EventId = 8133,
        Level = LogLevel.Warning,
        Message = "Confirm tool {ToolName} (scope={ToolScope}, requirement={EntityScope}) rejected before claim for caller {CallerSubjectHash}: {Reason}")]
    private partial void LogCallerOwnedPreClaimRejected(
        string toolName,
        string toolScope,
        string entityScope,
        string callerSubjectHash,
        string reason);
}
