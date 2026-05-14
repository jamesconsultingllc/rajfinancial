using Azure;
using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;

internal sealed partial class TableStorageConfirmationTokenStore
{
    [LoggerMessage(EventId = 8110, Level = LogLevel.Warning,
        Message = "Confirmation token store transient failure on attempt {Attempt}; retrying.")]
    private partial void LogTransientFailure(RequestFailedException ex, int attempt);

    [LoggerMessage(EventId = 8111, Level = LogLevel.Warning,
        Message = "Confirmation token store retries exhausted after {RetryAttempts} attempts.")]
    private partial void LogRetriesExhausted(int retryAttempts);

    [LoggerMessage(EventId = 8112, Level = LogLevel.Error,
        Message = "Confirmation token store unavailable.")]
    private partial void LogStoreUnavailable(RequestFailedException ex);

    [LoggerMessage(EventId = 8117, Level = LogLevel.Warning,
        Message = "Confirmation token cleanup batch failed; skipping {BatchSize} entries and continuing with remaining batches/pages.")]
    private partial void LogCleanupBatchFailed(RequestFailedException ex, int batchSize);

    [LoggerMessage(EventId = 8116, Level = LogLevel.Warning,
        Message = "Confirmation token cleanup hit page cap ({PageCount} pages, {Deleted} entries removed); remaining expired tokens will be removed on next run.")]
    private partial void LogCleanupPageCapReached(int pageCount, long deleted);
}
