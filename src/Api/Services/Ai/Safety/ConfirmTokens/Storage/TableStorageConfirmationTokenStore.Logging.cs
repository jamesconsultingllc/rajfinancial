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
}
