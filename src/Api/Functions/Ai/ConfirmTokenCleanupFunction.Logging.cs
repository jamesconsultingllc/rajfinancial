using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Functions.Ai;

internal sealed partial class ConfirmTokenCleanupFunction
{
    [LoggerMessage(EventId = 8113, Level = LogLevel.Warning,
        Message = "Confirmation token cleanup skipped: confirmation-token cleanup only runs when AI safety confirmation token storage is configured for Azure Table Storage.")]
    private partial void LogCleanupSkipped();

    [LoggerMessage(EventId = 8114, Level = LogLevel.Information,
        Message = "Confirmation token cleanup completed: {Deleted} rows deleted in {ElapsedMs}ms.")]
    private partial void LogCleanupCompleted(long deleted, double elapsedMs);

    [LoggerMessage(EventId = 8115, Level = LogLevel.Error,
        Message = "Confirmation token cleanup failed.")]
    private partial void LogCleanupFailed(System.Exception ex);
}
