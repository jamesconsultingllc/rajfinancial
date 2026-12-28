using System.Diagnostics;
using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;

// S1200: Table Storage adapter at the I/O boundary genuinely fans out across Azure.Data.Tables
// transaction primitives (TableTransactionAction, TableTransactionActionType, ETag,
// RequestFailedException + ~20 status-code catch sites covering issue/get/replace/delete/cleanup)
// plus DTO/options/telemetry. Splitting would just smear one-and-the-same Table-row state machine
// across multiple adapters with no real cohesion gain. PR-C R8 cleanup-best-effort fix added one
// dependency (LogCleanupBatchFailed source-gen artifact) that tipped fan-out from 30 to 31.
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Major Code Smell",
    "S1200:Classes should not be coupled to too many other classes (Single Responsibility Principle)",
    Justification = "Table Storage adapter; fan-out is intrinsic to the I/O surface, not a SRP failure.")]
internal sealed partial class TableStorageConfirmationTokenStore : IConfirmationTokenStore
{
    private const int RetryAttempts = 5;
    private const int JitterMaxMs = 50;
    private const int MaxCleanupPages = 100;
    private const string TableInitFailedReason = "table_init_failed";
    private const string RequestFailedReason = "request_failed";

    private readonly TableServiceClient _tableServiceClient;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TableStorageConfirmationTokenStore> _logger;
    private readonly TableProvisioning provisioning;
    private readonly string? boundTableName;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private TableClient? _cachedClient;

    /// <param name="tableServiceClient">Client for the confirm-token storage account.</param>
    /// <param name="options">AI options (table name, grace window).</param>
    /// <param name="timeProvider">Clock for issue/expiry timestamps.</param>
    /// <param name="logger">Store logger.</param>
    /// <param name="provisioning">
    /// Whether first use may create the table. Must come from the same options snapshot that
    /// built <paramref name="tableServiceClient"/>; the keyless identity path passes
    /// <see cref="TableProvisioning.RequireExisting"/>.
    /// </param>
    /// <param name="tableName">
    /// The keyless path's table name, read with <paramref name="tableServiceClient"/> and required with
    /// <see cref="TableProvisioning.RequireExisting"/>. The connection-string path passes none and reads the
    /// current name from <paramref name="options"/> at first use, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">A store that may not create its table is given no <paramref name="tableName"/>.</exception>
    /// <exception cref="ArgumentException">A store that may create its table is given a <paramref name="tableName"/>.</exception>
    public TableStorageConfirmationTokenStore(
        TableServiceClient tableServiceClient,
        IOptionsMonitor<AiOptions> options,
        TimeProvider timeProvider,
        ILogger<TableStorageConfirmationTokenStore> logger,
        TableProvisioning provisioning = TableProvisioning.CreateIfMissing,
        string? tableName = null)
    {
        ArgumentNullException.ThrowIfNull(tableServiceClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _tableServiceClient = tableServiceClient;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
        this.provisioning = provisioning;
        // A keyless store keeps the name read with its client and never refills a missing one from later options.
        if (provisioning != TableProvisioning.CreateIfMissing)
            boundTableName = tableName ?? throw new ArgumentNullException(nameof(tableName), TableStorageConstraints.KeylessTableNameMissing);
        else if (tableName is not null)
            throw new ArgumentException(TableStorageConstraints.ConnectionStringTableNameGiven, nameof(tableName));
    }

    public async Task<string> IssueAsync(
        string callerSubjectHash,
        string toolScope,
        string toolName,
        string payloadHashSha256,
        string? entityId,
        TimeSpan ttl,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolScope);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadHashSha256);
        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), ttl, "TTL must be positive.");
        }

        var client = await GetClientAsync(ct).ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow();

        var rawToken = ConfirmTokenStoreHelpers.GenerateRawToken();
        var tokenSha = ConfirmTokenStoreHelpers.ComputeSha256Hex(rawToken);

        var entry = new ConfirmationTokenEntry
        {
            TokenSha256 = tokenSha,
            CallerSubjectHash = callerSubjectHash,
            ToolScope = toolScope,
            ToolName = toolName,
            PayloadHashSha256 = payloadHashSha256,
            EntityId = entityId,
            State = ConfirmationTokenState.Issued,
            IssuedAt = now,
            ExpiresAt = now + ttl,
            InFlightSince = null,
            ResultPayloadJson = null,
            ETag = null,
        };

        var entity = ConfirmationTokenTableEntity.FromEntry(entry);

        try
        {
            await client.AddEntityAsync(entity, ct).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            throw new InvalidOperationException(
                $"Confirmation token collision for token hash '{tokenSha}'.", ex);
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }

        return rawToken;
    }

    public async Task<ConfirmTokenClaimResult> ClaimAsync(
        string rawToken,
        string callerSubjectHash,
        string presentedPayloadHashSha256,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(presentedPayloadHashSha256);

        var client = await GetClientAsync(ct).ConfigureAwait(false);
        var tokenSha = ConfirmTokenStoreHelpers.ComputeSha256Hex(rawToken);
        var partitionKey = ConfirmTokenStoreHelpers.ComputePartitionKey(callerSubjectHash);
        var grace = _options.CurrentValue.Safety.Confirm.InFlightGrace;

        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            var (outcome, retry) = await TryClaimOnceAsync(
                client, partitionKey, tokenSha, callerSubjectHash,
                presentedPayloadHashSha256, grace, attempt, ct).ConfigureAwait(false);

            if (!retry)
            {
                return outcome!;
            }
        }

        LogRetriesExhausted(RetryAttempts);
        throw new InvalidOperationException("CAS retries exhausted on ClaimAsync.");
    }

    private async Task<(ConfirmTokenClaimResult? outcome, bool retry)> TryClaimOnceAsync(
        TableClient client,
        string partitionKey,
        string tokenSha,
        string callerSubjectHash,
        string presentedPayloadHashSha256,
        TimeSpan grace,
        int attempt,
        CancellationToken ct)
    {
        ConfirmationTokenTableEntity? entity;
        try
        {
            entity = await ConfirmTokenStoreHelpers
                .GetEntityOrNullAsync(client, partitionKey, tokenSha, ct)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return (null, true);
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }

        if (entity is null)
        {
            return (ConfirmTokenClaimResult.NotFound(), false);
        }

        var current = entity.ToEntry();
        var preCas = EvaluateClaimDecision(current, callerSubjectHash, presentedPayloadHashSha256, _timeProvider.GetUtcNow(), grace);
        if (preCas is not null)
        {
            return (preCas, false);
        }

        return await TryGrantClaimAsync(client, entity, current, partitionKey, tokenSha, attempt, ct)
            .ConfigureAwait(false);
    }

    private static ConfirmTokenClaimResult? EvaluateClaimDecision(
        ConfirmationTokenEntry current,
        string expectedCallerSubjectHash,
        string presentedPayloadHashSha256,
        DateTimeOffset now,
        TimeSpan grace)
    {
        if (!string.Equals(current.CallerSubjectHash, expectedCallerSubjectHash, StringComparison.Ordinal))
        {
            return ConfirmTokenClaimResult.CallerMismatch();
        }

        if (current.State == ConfirmationTokenState.Completed)
        {
            return string.Equals(current.PayloadHashSha256, presentedPayloadHashSha256, StringComparison.Ordinal)
                ? ConfirmTokenClaimResult.AlreadyCompleted(current)
                : ConfirmTokenClaimResult.HashMismatch();
        }

        if (now > current.ExpiresAt)
        {
            return ConfirmTokenClaimResult.Expired();
        }

        if (!string.Equals(current.PayloadHashSha256, presentedPayloadHashSha256, StringComparison.Ordinal))
        {
            return ConfirmTokenClaimResult.HashMismatch();
        }

        if (current.State == ConfirmationTokenState.InFlight)
        {
            var inflightSince = current.InFlightSince ?? current.IssuedAt;
            return now - inflightSince > grace
                ? ConfirmTokenClaimResult.ExecutionIncomplete()
                : ConfirmTokenClaimResult.InFlightResult();
        }

        return null;
    }

    private async Task<(ConfirmTokenClaimResult? outcome, bool retry)> TryGrantClaimAsync(
        TableClient client,
        ConfirmationTokenTableEntity entity,
        ConfirmationTokenEntry current,
        string partitionKey,
        string tokenSha,
        int attempt,
        CancellationToken ct)
    {
        var next = current with
        {
            State = ConfirmationTokenState.InFlight,
            InFlightSince = _timeProvider.GetUtcNow(),
        };

        var nextEntity = ConfirmationTokenTableEntity.FromEntry(next);
        nextEntity.ETag = entity.ETag;

        try
        {
            var resp = await client.UpdateEntityAsync(
                nextEntity, entity.ETag, TableUpdateMode.Replace, ct).ConfigureAwait(false);
            var updated = next with { ETag = resp.Headers.ETag?.ToString() };
            return (ConfirmTokenClaimResult.Granted(updated), false);
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsConflict(ex.Status))
        {
            var lost = await ResolveLostCasOutcomeAsync(client, partitionKey, tokenSha, ct)
                .ConfigureAwait(false);
            return (lost, false);
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return (null, true);
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }
    }

    public async Task CompleteAsync(
        string rawToken,
        string callerSubjectHash,
        string resultPayloadJson,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ArgumentNullException.ThrowIfNull(resultPayloadJson);

        var client = await GetClientAsync(ct).ConfigureAwait(false);
        var tokenSha = ConfirmTokenStoreHelpers.ComputeSha256Hex(rawToken);
        var partitionKey = ConfirmTokenStoreHelpers.ComputePartitionKey(callerSubjectHash);

        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            var done = await TryCompleteOnceAsync(
                client, partitionKey, tokenSha, callerSubjectHash, resultPayloadJson, attempt, ct)
                .ConfigureAwait(false);
            if (done)
            {
                return;
            }
        }

        LogRetriesExhausted(RetryAttempts);
        throw new InvalidOperationException("CAS retries exhausted on CompleteAsync.");
    }

    private async Task<bool> TryCompleteOnceAsync(
        TableClient client,
        string partitionKey,
        string tokenSha,
        string callerSubjectHash,
        string resultPayloadJson,
        int attempt,
        CancellationToken ct)
    {
        var (entity, wasTransient) = await FetchForMutationAsync(client, partitionKey, tokenSha, attempt, ct)
            .ConfigureAwait(false);

        if (entity is null)
        {
            if (wasTransient)
            {
                // transient — retry the CAS loop
                return false;
            }
            throw new InvalidOperationException("Confirmation token not found.");
        }

        var current = entity.ToEntry();
        EnsureCompletable(current, callerSubjectHash, tokenSha);

        var next = current with
        {
            State = ConfirmationTokenState.Completed,
            ResultPayloadJson = resultPayloadJson,
        };

        var nextEntity = ConfirmationTokenTableEntity.FromEntry(next);
        nextEntity.ETag = entity.ETag;

        try
        {
            await client.UpdateEntityAsync(
                nextEntity, entity.ETag, TableUpdateMode.Replace, ct).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsConflict(ex.Status))
        {
            return false;
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return false;
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }
    }

    private static void EnsureCompletable(ConfirmationTokenEntry current, string callerSubjectHash, string tokenSha)
    {
        if (!string.Equals(current.CallerSubjectHash, callerSubjectHash, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Caller mismatch on confirmation token complete.");
        }

        if (current.State != ConfirmationTokenState.InFlight)
        {
            throw new InvalidOperationException(
                $"Confirmation token '{tokenSha}' must be InFlight to complete; current state is {current.State}.");
        }
    }

    public async Task AbandonAsync(
        string rawToken,
        string callerSubjectHash,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);

        TableClient client;
        try
        {
            client = await GetClientAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Abandon is best-effort: the store-unavailable failure has already been
            // logged + activity-tagged inside GetClientAsync. Swallow to preserve
            // no-throw semantics; the InFlight token will time out via grace and
            // be re-claimable, and CleanupExpiredAsync sweeps it on the next run.
            return;
        }
        var tokenSha = ConfirmTokenStoreHelpers.ComputeSha256Hex(rawToken);
        var partitionKey = ConfirmTokenStoreHelpers.ComputePartitionKey(callerSubjectHash);

        for (var attempt = 0; attempt < RetryAttempts; attempt++)
        {
            var done = await TryAbandonOnceAsync(
                client, partitionKey, tokenSha, callerSubjectHash, attempt, ct).ConfigureAwait(false);
            if (done)
            {
                return;
            }
        }
    }

    private async Task<bool> TryAbandonOnceAsync(
        TableClient client,
        string partitionKey,
        string tokenSha,
        string callerSubjectHash,
        int attempt,
        CancellationToken ct)
    {
        ConfirmationTokenTableEntity? entity;
        try
        {
            entity = await ConfirmTokenStoreHelpers
                .GetEntityOrNullAsync(client, partitionKey, tokenSha, ct)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return false;
        }
        catch (RequestFailedException ex)
        {
            // Best-effort: log + tag activity so auth/timeout/misconfig is visible
            // in telemetry, then return true (no retry, no throw). The InFlight
            // token will time out via grace and CleanupExpiredAsync sweeps it.
            HandleStoreFailure(ex, Activity.Current);
            return true;
        }

        if (entity is null)
        {
            return true;
        }

        var current = entity.ToEntry();
        if (!ShouldAbandon(current, callerSubjectHash))
        {
            return true;
        }

        var next = current with
        {
            State = ConfirmationTokenState.Issued,
            InFlightSince = null,
        };
        var nextEntity = ConfirmationTokenTableEntity.FromEntry(next);
        nextEntity.ETag = entity.ETag;

        try
        {
            await client.UpdateEntityAsync(
                nextEntity, entity.ETag, TableUpdateMode.Replace, ct).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsConflict(ex.Status))
        {
            return true;
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return false;
        }
        catch (RequestFailedException ex)
        {
            // Best-effort: log + tag activity so non-transient/non-conflict
            // failures (auth, timeout, etc.) remain visible in telemetry rather
            // than masquerading as a successful abandon.
            HandleStoreFailure(ex, Activity.Current);
            return true;
        }
    }

    private static bool ShouldAbandon(ConfirmationTokenEntry current, string callerSubjectHash) =>
        string.Equals(current.CallerSubjectHash, callerSubjectHash, StringComparison.Ordinal)
        && current.State == ConfirmationTokenState.InFlight;

    public async Task<long> CleanupExpiredAsync(
        DateTimeOffset olderThan,
        CancellationToken ct)
    {
        TableClient client;
        try
        {
            client = await GetClientAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // GetClientAsync wraps table-init RequestFailedException in
            // InvalidOperationException after calling HandleStoreFailure
            // (which already logs + tags the activity). Cleanup is best-effort
            // per IConfirmationTokenStore contract; swallow and return 0.
            // A separate catch for the underlying Azure exception is
            // unnecessary here because GetClientAsync never lets it escape.
            return 0;
        }

        var filter = TableClient.CreateQueryFilter($"ExpiresAt lt {olderThan}");
        long deleted = 0;

        try
        {
            var pages = client.QueryAsync<ConfirmationTokenTableEntity>(
                filter,
                maxPerPage: 100,
                select: new[] { "PartitionKey", "RowKey" },
                cancellationToken: ct);

            var pageCount = 0;
            await foreach (var page in pages.AsPages().WithCancellation(ct).ConfigureAwait(false))
            {
                deleted += await DeletePageAsync(client, page.Values, ct).ConfigureAwait(false);
                pageCount++;
                if (pageCount >= MaxCleanupPages)
                {
                    LogCleanupPageCapReached(pageCount, deleted);
                    break;
                }
            }
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
        }

        return deleted;
    }

    private async Task<long> DeletePageAsync(
        TableClient client,
        IReadOnlyList<ConfirmationTokenTableEntity> entities,
        CancellationToken ct)
    {
        long deleted = 0;
        foreach (var partitionGroup in entities.GroupBy(e => e.PartitionKey))
        {
            var batch = new List<TableTransactionAction>();
            foreach (var entity in partitionGroup)
            {
                // Cleanup is unconditional reaping of expired rows; do not
                // require optimistic concurrency. Entities here are projections
                // (PartitionKey + RowKey only) so entity.ETag is the default
                // value and would fail the precondition. ETag.All matches any.
                batch.Add(new TableTransactionAction(
                    TableTransactionActionType.Delete, entity, ETag.All));
                if (batch.Count >= TableStorageConstraints.MaxTransactionActions)
                {
                    deleted += await ConfirmTokenStoreHelpers
                        .TrySubmitBatchAsync(client, batch, OnCleanupBatchFailure, ct)
                        .ConfigureAwait(false);
                    batch.Clear();
                }
            }
            if (batch.Count > 0)
            {
                deleted += await ConfirmTokenStoreHelpers
                    .TrySubmitBatchAsync(client, batch, OnCleanupBatchFailure, ct)
                    .ConfigureAwait(false);
            }
        }
        return deleted;
    }

    private void OnCleanupBatchFailure(RequestFailedException ex, int batchSize)
    {
        // Best-effort cleanup: a single transient failure cannot stop the
        // whole sweep. Mirrors TableStorageRateLimitStore's per-batch swallow.
        AiSafetyTelemetry.RecordConfirmCleanupBatchFailed(_logger);
        LogCleanupBatchFailed(ex, batchSize);
    }

    private async Task<(ConfirmationTokenTableEntity? entity, bool wasTransient)> FetchForMutationAsync(
        TableClient client,
        string partitionKey,
        string tokenSha,
        int attempt,
        CancellationToken ct)
    {
        try
        {
            var entity = await ConfirmTokenStoreHelpers
                .GetEntityOrNullAsync(client, partitionKey, tokenSha, ct)
                .ConfigureAwait(false);
            return (entity, false);
        }
        catch (RequestFailedException ex) when (ConfirmTokenStoreHelpers.IsTransient(ex))
        {
            LogTransientFailure(ex, attempt);
            await ConfirmTokenStoreHelpers.DelayJitterAsync(JitterMaxMs, ct).ConfigureAwait(false);
            return (null, true);
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }
    }

    private async Task<ConfirmTokenClaimResult> ResolveLostCasOutcomeAsync(
        TableClient client,
        string partitionKey,
        string tokenSha,
        CancellationToken ct)
    {
        ConfirmationTokenTableEntity? entity;
        try
        {
            entity = await ConfirmTokenStoreHelpers
                .GetEntityOrNullAsync(client, partitionKey, tokenSha, ct)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException ex)
        {
            HandleStoreFailure(ex, Activity.Current);
            throw new InvalidOperationException("Confirmation token store unavailable.", ex);
        }

        if (entity is null)
        {
            return ConfirmTokenClaimResult.NotFound();
        }

        var current = entity.ToEntry();
        return current.State switch
        {
            ConfirmationTokenState.Completed => ConfirmTokenClaimResult.AlreadyCompleted(current),
            _ => ConfirmTokenClaimResult.InFlightResult(),
        };
    }

    private async Task<TableClient> GetClientAsync(CancellationToken ct)
    {
        if (_cachedClient is not null)
        {
            return _cachedClient;
        }

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cachedClient is not null)
            {
                return _cachedClient;
            }

            var tableName = boundTableName ?? _options.CurrentValue.Safety.Confirm.Storage.TableName;
            try
            {
                var client = _tableServiceClient.GetTableClient(tableName);
                if (provisioning == TableProvisioning.CreateIfMissing)
                {
                    await client.CreateIfNotExistsAsync(ct).ConfigureAwait(false);
                }

                _cachedClient = client;
                return client;
            }
            catch (RequestFailedException ex)
            {
                LogStoreUnavailable(ex);
                Activity.Current?.SetStatus(ActivityStatusCode.Error, TableInitFailedReason);
                Activity.Current?.SetTag(AiSafetyTelemetry.TagErrorType, ex.GetType().Name);
                throw new InvalidOperationException("Confirmation token store unavailable.", ex);
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    private void HandleStoreFailure(RequestFailedException ex, Activity? activity)
    {
        LogStoreUnavailable(ex);
        activity?.SetStatus(ActivityStatusCode.Error, RequestFailedReason);
        activity?.SetTag(AiSafetyTelemetry.TagErrorType, ex.GetType().Name);
    }
}
