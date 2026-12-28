using System.Diagnostics;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Functions.Ai;

/// <summary>
///     Weekly timer that sweeps expired AI confirmation-token rows from Azure
///     Table Storage. Table Storage has no native TTL, so we rely on this
///     scheduled sweep to keep the table from accumulating dead rows
///     indefinitely. Only runs when AI safety confirmation-token storage is
///     configured for Azure Table Storage.
/// </summary>
internal sealed partial class ConfirmTokenCleanupFunction(
    IConfirmationTokenStore store,
    IOptionsMonitor<AiOptions> optionsMonitor,
    TimeProvider timeProvider,
    ILogger<ConfirmTokenCleanupFunction> logger)
{
    private const string Schedule = "0 0 4 * * 0";

    [Function("AiConfirmTokenCleanup")]
    public async Task Run(
        [TimerTrigger(Schedule)] TimerInfo timer,
        CancellationToken cancellationToken)
    {
        var confirm = optionsMonitor.CurrentValue.Safety.Confirm;
        if (confirm.Storage.Type != AiConfirmTokenStorageType.Azure)
        {
            LogCleanupSkipped();
            return;
        }

        var olderThan = timeProvider.GetUtcNow() - confirm.CleanupRetention;
        var stopwatch = Stopwatch.StartNew();
        using var span = AiSafetyTelemetry.StartConfirmTokenCleanup(logger, out var activity);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmCleanupOlderThan, olderThan.ToString("O"));

        long deleted;
        try
        {
            deleted = await store.CleanupExpiredAsync(olderThan, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            AiSafetyTelemetry.RecordConfirmCleanupDuration(logger, stopwatch.Elapsed.TotalMilliseconds);
            activity?.SetTag(AiSafetyTelemetry.TagErrorType, ex.GetType().Name);
            activity?.SetStatus(ActivityStatusCode.Error);
            LogCleanupFailed(ex);
            return;
        }

        stopwatch.Stop();
        AiSafetyTelemetry.RecordConfirmCleanupDuration(logger, stopwatch.Elapsed.TotalMilliseconds);
        AiSafetyTelemetry.RecordConfirmCleanupRowsDeleted(logger, deleted);
        activity?.SetTag(AiSafetyTelemetry.TagConfirmCleanupRowsDeleted, deleted);
        LogCleanupCompleted(deleted, stopwatch.Elapsed.TotalMilliseconds);
    }
}
