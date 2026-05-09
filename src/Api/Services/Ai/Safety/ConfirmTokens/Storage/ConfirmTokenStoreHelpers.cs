using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Data.Tables;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;

internal static class ConfirmTokenStoreHelpers
{
    public static bool IsConflict(int status) => status is 409 or 412;

    public static bool IsTransient(RequestFailedException ex) =>
        ex.Status is 408 or 429 or 500 or 502 or 503 or 504;

    public static Task DelayJitterAsync(int maxMs, CancellationToken cancellationToken)
    {
        if (maxMs <= 0)
        {
            return Task.CompletedTask;
        }
        var delay = Random.Shared.Next(0, maxMs + 1);
        return Task.Delay(delay, cancellationToken);
    }

    public static string ComputeSha256Hex(string input)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    public static string GenerateRawToken()
    {
        var rawTokenBytes = RandomNumberGenerator.GetBytes(32);
        var b64 = Convert.ToBase64String(rawTokenBytes);
        return b64.Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static string ComputePartitionKey(string callerSubjectHash) =>
        callerSubjectHash.Length >= 32 ? callerSubjectHash[..32] : callerSubjectHash;

    public static async Task<ConfirmationTokenTableEntity?> GetEntityOrNullAsync(
        TableClient client,
        string partitionKey,
        string rowKey,
        CancellationToken cancellationToken)
    {
        var response = await client.GetEntityIfExistsAsync<ConfirmationTokenTableEntity>(
            partitionKey, rowKey, cancellationToken: cancellationToken).ConfigureAwait(false);
        return response.HasValue ? response.Value : null;
    }

    public static async Task<long> SubmitBatchAsync(
        TableClient client,
        List<TableTransactionAction> batch,
        CancellationToken cancellationToken)
    {
        await client.SubmitTransactionAsync(batch, cancellationToken).ConfigureAwait(false);
        return batch.Count;
    }

    /// <summary>
    /// Best-effort batch submit for cleanup paths. On <see cref="RequestFailedException"/>
    /// invokes <paramref name="onFailure"/> (for log + telemetry) and returns 0
    /// so the caller can continue with the next batch / page. Mirrors the
    /// per-batch swallow pattern in <c>TableStorageRateLimitStore.SubmitDeleteBatchAsync</c>.
    /// </summary>
    public static async Task<long> TrySubmitBatchAsync(
        TableClient client,
        List<TableTransactionAction> batch,
        Action<RequestFailedException, int> onFailure,
        CancellationToken cancellationToken)
    {
        try
        {
            return await SubmitBatchAsync(client, batch, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex)
        {
            onFailure(ex, batch.Count);
            return 0;
        }
    }
}
