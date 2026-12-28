using System.Diagnostics;
using System.Globalization;
using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Services.RateLimit.Storage;

/// <summary>
///     Azure Table Storage implementation of <see cref="IRateLimitStore" />.
/// </summary>
/// <remarks>
///     <para>
///         <b>Atomicity:</b> Both the per-minute and per-hour counters live in the same Azure
///         partition (the hashed user id) so they are updated in a single entity-group
///         transaction. The ETag on each row gives optimistic concurrency: a concurrent
///         request that already advanced one of the counters will collide on
///         <c>SubmitTransactionAsync</c> with HTTP 409 (insert-on-existing) or 412 (precondition
///         failed) and we retry with full-jitter backoff up to <see cref="RateLimitOptions.RetryAttempts" />.
///     </para>
///     <para>
///         <b>Multi-window semantics (Option A):</b> If either the minute OR the hour window
///         would be exceeded by allowing this request, we reject WITHOUT writing. We do not
///         increment one window then reject on the other.
///     </para>
///     <para>
///         <b>Failure handling:</b> Transient/unavailable storage errors do NOT count as
///         "limit exceeded" — they are reported via <see cref="RateLimitDecision.StoreUnavailable" />
///         so the caller (middleware) can apply the policy's <see cref="RateLimitFailureMode" />.
///     </para>
/// </remarks>
internal sealed partial class TableStorageRateLimitStore : IRateLimitStore
{
    private const string TableInitFailedReason = "table_init_failed";
    private const string RequestFailedReason = "request_failed";
    private const string CLEANUP_TABLE_INIT_FAILED_REASON = "cleanup_table_init_failed";

    private readonly TableServiceClient tableServiceClient;
    private readonly IOptionsMonitor<RateLimitOptions> optionsMonitor;
    private readonly ILogger<TableStorageRateLimitStore> logger;
    private readonly TimeProvider timeProvider;
    private readonly TableProvisioning provisioning;
    private readonly string? boundTableName;
    private readonly SemaphoreSlim initLock = new(1, 1);
    private TableClient? cachedClient;

    /// <param name="tableServiceClient">Client for the rate-limit storage account.</param>
    /// <param name="optionsMonitor">Rate-limit options (table name, retry budget).</param>
    /// <param name="logger">Store logger.</param>
    /// <param name="timeProvider">Clock used for window keys.</param>
    /// <param name="provisioning">
    ///     Whether first use may create the table. Must come from the same options snapshot that
    ///     built <paramref name="tableServiceClient" />; the keyless identity path passes
    ///     <see cref="TableProvisioning.RequireExisting" />.
    /// </param>
    /// <param name="tableName">
    ///     The keyless path's table name, read with <paramref name="tableServiceClient" /> and required with
    ///     <see cref="TableProvisioning.RequireExisting" />. The connection-string path passes none and reads
    ///     the current name from <paramref name="optionsMonitor" /> at first use, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">A store that may not create its table is given no <paramref name="tableName" />.</exception>
    /// <exception cref="ArgumentException">A store that may create its table is given a <paramref name="tableName" />.</exception>
    public TableStorageRateLimitStore(
        TableServiceClient tableServiceClient,
        IOptionsMonitor<RateLimitOptions> optionsMonitor,
        ILogger<TableStorageRateLimitStore> logger,
        TimeProvider timeProvider,
        TableProvisioning provisioning = TableProvisioning.CreateIfMissing,
        string? tableName = null)
    {
        ArgumentNullException.ThrowIfNull(tableServiceClient);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.tableServiceClient = tableServiceClient;
        this.optionsMonitor = optionsMonitor;
        this.logger = logger;
        this.timeProvider = timeProvider;
        this.provisioning = provisioning;
        // A keyless store keeps the name read with its client and never refills a missing one from later options.
        if (provisioning != TableProvisioning.CreateIfMissing)
            boundTableName = tableName ?? throw new ArgumentNullException(nameof(tableName), TableStorageConstraints.KeylessTableNameMissing);
        else if (tableName is not null)
            throw new ArgumentException(TableStorageConstraints.ConnectionStringTableNameGiven, nameof(tableName));
    }

    /// <summary>
    ///     Returns the cached <see cref="TableClient" />, initializing it on first use.
    ///     Unlike <c>Lazy&lt;Task&lt;TableClient&gt;&gt;</c>, only the SUCCESS path is cached:
    ///     a transient failure during initialization (e.g., Storage/Azurite briefly down at startup)
    ///     leaves <see cref="cachedClient" /> null so the next request retries init rather than
    ///     replaying the original exception forever.
    /// </summary>
    private async Task<TableClient> GetTableClientAsync(CancellationToken cancellationToken)
    {
        if (cachedClient is not null) return cachedClient;
        await initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cachedClient is not null) return cachedClient;
            cachedClient = await InitializeTableClientAsync(cancellationToken).ConfigureAwait(false);
            return cachedClient;
        }
        finally
        {
            initLock.Release();
        }
    }

    public async Task<RateLimitDecision> TryConsumeAsync(
        string userIdHash,
        RateLimitPolicy policy,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userIdHash);
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.IsNoOp)
            return RateLimitDecision.Allow();

        var options = optionsMonitor.CurrentValue;
        var sw = Stopwatch.StartNew();
        using var activity = RateLimitTelemetry.StartActivity(RateLimitTelemetry.ActivityStoreTryConsume);

        try
        {
            TableClient client;
            try
            {
                client = await GetTableClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (RequestFailedException ex)
            {
                return HandleStoreFailure(activity, ex, policy, TableInitFailedReason);
            }

            for (var attempt = 0; attempt < options.RetryAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Recompute now/row keys per attempt so that retries crossing a minute/hour
                // boundary count against the *current* window — not the window the request
                // entered on. Otherwise contention + backoff produces false rejects and
                // misleading Retry-After values near boundaries.
                var now = timeProvider.GetUtcNow();
                var (minRow, hourRow) = ComputeRowKeys(now);
                try
                {
                    var decision = await TryConsumeAttemptAsync(
                        client, userIdHash, minRow, hourRow, now, policy, cancellationToken).ConfigureAwait(false);
                    if (decision is not null)
                        return decision;

                    // Conflict — retry with full-jitter backoff.
                    await DelayJitterAsync(options.JitterMaxMs, cancellationToken).ConfigureAwait(false);
                }
                catch (RequestFailedException ex) when (IsTransient(ex))
                {
                    LogStoreTransientError(ex, attempt);
                    await DelayJitterAsync(options.JitterMaxMs, cancellationToken).ConfigureAwait(false);
                }
                catch (RequestFailedException ex)
                {
                    // The minute and hour reads run in parallel: a failure on one read while the other
                    // observed the caller's cancellation is reported as that cancellation, not as a
                    // policy decision.
                    cancellationToken.ThrowIfCancellationRequested();
                    return HandleStoreFailure(activity, ex, policy, RequestFailedReason);
                }
            }

            // A last attempt that ended in a transient failure or conflict after the caller canceled
            // (no jitter delay is left to observe the token) is reported as that cancellation.
            cancellationToken.ThrowIfCancellationRequested();

            // Exhausted retry budget.
            RateLimitTelemetry.RecordStoreError("retry_exhausted");
            LogStoreRetryExhausted(options.RetryAttempts);
            return ApplyFailureMode(policy);
        }
        finally
        {
            sw.Stop();
            RateLimitTelemetry.RecordStoreDuration(sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>
    ///     Performs one read-decide-write cycle. Returns:
    ///     <list type="bullet">
    ///         <item><c>RateLimitDecision.Allow()</c> if both windows had room AND the write succeeded.</item>
    ///         <item><c>RateLimitDecision.RejectWindow(...)</c> if either window is exhausted (no write).</item>
    ///         <item><c>null</c> if the write hit a concurrency conflict — caller retries.</item>
    ///     </list>
    /// </summary>
    private static async Task<RateLimitDecision?> TryConsumeAttemptAsync(
        TableClient client,
        string userIdHash,
        string minRow,
        string hourRow,
        DateTimeOffset now,
        RateLimitPolicy policy,
        CancellationToken ct)
    {
        // Minute and hour entities live on independent rows; read them concurrently
        // to halve the read latency on the hot path. TableClient is thread-safe.
        var minTask = GetEntityOrNullAsync(client, userIdHash, minRow, ct);
        var hourTask = GetEntityOrNullAsync(client, userIdHash, hourRow, ct);
        await Task.WhenAll(minTask, hourTask).ConfigureAwait(false);
        var minEntity = minTask.Result;
        var hourEntity = hourTask.Result;

        var nextMin = (minEntity?.Count ?? 0) + 1;
        var nextHour = (hourEntity?.Count ?? 0) + 1;

        if (nextHour > policy.RequestsPerHour)
        {
            var retry = NextHourBoundary(now) - now;
            return RateLimitDecision.RejectWindow(RateLimitWindow.Hour, retry);
        }

        if (nextMin > policy.RequestsPerMinute)
        {
            var retry = NextMinuteBoundary(now) - now;
            return RateLimitDecision.RejectWindow(RateLimitWindow.Minute, retry);
        }

        var minActions = BuildAction(userIdHash, minRow, nextMin, NextMinuteBoundary(now), minEntity);
        var hourActions = BuildAction(userIdHash, hourRow, nextHour, NextHourBoundary(now), hourEntity);

        try
        {
            await client.SubmitTransactionAsync([minActions, hourActions], ct).ConfigureAwait(false);
            return RateLimitDecision.Allow();
        }
        catch (TableTransactionFailedException ex) when (IsConflict(ex.Status))
        {
            return null;
        }
        catch (RequestFailedException ex) when (IsConflict(ex.Status))
        {
            return null;
        }
    }

    private static (string MinRow, string HourRow) ComputeRowKeys(DateTimeOffset now)
    {
        var min = "min:" + now.UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var hour = "hour:" + now.UtcDateTime.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);
        return (min, hour);
    }

    private static DateTimeOffset NextMinuteBoundary(DateTimeOffset now)
    {
        var truncated = new DateTimeOffset(
            now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);
        return truncated.AddMinutes(1);
    }

    private static DateTimeOffset NextHourBoundary(DateTimeOffset now)
    {
        var truncated = new DateTimeOffset(
            now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        return truncated.AddHours(1);
    }

    private static TableTransactionAction BuildAction(
        string partitionKey,
        string rowKey,
        long count,
        DateTimeOffset expiresAt,
        RateLimitCounterEntity? existing)
    {
        var entity = new RateLimitCounterEntity
        {
            PartitionKey = partitionKey,
            RowKey = rowKey,
            Count = count,
            ExpiresAt = expiresAt,
        };

        if (existing is null)
        {
            return new TableTransactionAction(TableTransactionActionType.Add, entity);
        }

        entity.ETag = existing.ETag;
        return new TableTransactionAction(TableTransactionActionType.UpdateReplace, entity, existing.ETag);
    }

    private static async Task<RateLimitCounterEntity?> GetEntityOrNullAsync(
        TableClient client, string pk, string rk, CancellationToken ct)
    {
        var response = await client
            .GetEntityIfExistsAsync<RateLimitCounterEntity>(pk, rk, cancellationToken: ct)
            .ConfigureAwait(false);
        return response.HasValue ? response.Value : null;
    }

    private static bool IsConflict(int status) => status is 409 or 412;

    private static bool IsTransient(RequestFailedException ex) =>
        ex.Status is 408 or 429 or 500 or 502 or 503 or 504;

    private static Task DelayJitterAsync(int maxMs, CancellationToken ct)
    {
        if (maxMs <= 0) return Task.CompletedTask;
        // Full-jitter backoff in [0, maxMs] inclusive (AWS Architecture Blog recipe).
        // Random.Shared.Next(min, max) is exclusive on max, so pass maxMs + 1.
        var delay = Random.Shared.Next(0, maxMs + 1);
        return Task.Delay(delay, ct);
    }

    private RateLimitDecision HandleStoreFailure(
        Activity? activity, RequestFailedException ex, RateLimitPolicy policy, string failureReason)
    {
        activity?.SetStatus(ActivityStatusCode.Error, failureReason);
        activity?.SetTag(RateLimitTelemetry.ErrorTypeTag, ex.GetType().Name);
        RateLimitTelemetry.RecordStoreError(failureReason);
        LogStoreUnavailable(ex);
        return ApplyFailureMode(policy);
    }

    private static RateLimitDecision ApplyFailureMode(RateLimitPolicy policy) =>
        policy.FailureMode == RateLimitFailureMode.FailClosed
            ? RateLimitDecision.RejectFailClosed(TimeSpan.FromSeconds(60))
            : RateLimitDecision.AllowFailOpen();

    private async Task<TableClient> InitializeTableClientAsync(CancellationToken cancellationToken)
    {
        var client = tableServiceClient.GetTableClient(boundTableName ?? optionsMonitor.CurrentValue.TableName);
        if (provisioning == TableProvisioning.CreateIfMissing)
            await client.CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
        return client;
    }

    public async Task<long> CleanupExpiredAsync(DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        TableClient client;
        try
        {
            client = await GetTableClientAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex)
        {
            RateLimitTelemetry.RecordStoreError(CLEANUP_TABLE_INIT_FAILED_REASON);
            LogStoreUnavailable(ex);
            return 0;
        }

        long deleted = 0;
        // NOTE: ExpiresAt is not part of PartitionKey/RowKey, so this filter forces a full
        // table scan. Acceptable today: cleanup runs weekly, rows are bounded by per-user
        // per-minute/hour retention, and pagination with batched deletes keeps memory flat.
        // Tracked as follow-up for time-bucketed partition redesign if scan latency grows.
        // CreateQueryFilter formats the DateTimeOffset with full precision (round-trip "o"),
        // avoiding the seconds-truncation that hand-rolled `yyyy-MM-ddTHH:mm:ssZ` introduced.
        var filter = TableClient.CreateQueryFilter($"ExpiresAt lt {olderThan}");
        var pages = client.QueryAsync<RateLimitCounterEntity>(
            filter, maxPerPage: 100, cancellationToken: cancellationToken);

        var batch = new List<TableTransactionAction>();
        string? currentPartition = null;
        var firstPageRead = false;

        try
        {
            await foreach (var page in pages.AsPages().ConfigureAwait(false))
            {
                firstPageRead = true;
                foreach (var entity in page.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    currentPartition ??= entity.PartitionKey;

                    if (entity.PartitionKey != currentPartition || batch.Count >= TableStorageConstraints.MaxTransactionActions)
                    {
                        deleted += await SubmitDeleteBatchAsync(client, batch, cancellationToken).ConfigureAwait(false);
                        batch.Clear();
                        currentPartition = entity.PartitionKey;
                    }

                    batch.Add(new TableTransactionAction(TableTransactionActionType.Delete, entity, entity.ETag));
                }
            }
        }
        catch (RequestFailedException ex) when (provisioning == TableProvisioning.RequireExisting && !firstPageRead)
        {
            // Keyless mode does no table I/O at initialization, so its first query page is the first
            // table access: give a failure there (identity, permission or missing table) the same
            // zero-result outcome as a failed legacy table init (AB#674). Caller cancellation that
            // raced the failure, and failures after a page was read (even an empty one), still propagate.
            cancellationToken.ThrowIfCancellationRequested();
            RateLimitTelemetry.RecordStoreError(CLEANUP_TABLE_INIT_FAILED_REASON);
            LogStoreUnavailable(ex);
            return 0;
        }

        if (batch.Count > 0)
            deleted += await SubmitDeleteBatchAsync(client, batch, cancellationToken).ConfigureAwait(false);

        return deleted;
    }

    private async Task<long> SubmitDeleteBatchAsync(
        TableClient client,
        List<TableTransactionAction> batch,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 0) return 0;
        try
        {
            await client.SubmitTransactionAsync(batch, cancellationToken).ConfigureAwait(false);
            return batch.Count;
        }
        catch (RequestFailedException ex)
        {
            // Best-effort cleanup: drop the batch and continue.
            RateLimitTelemetry.RecordStoreError("cleanup_batch_failed");
            LogStoreUnavailable(ex);
            return 0;
        }
    }
}
