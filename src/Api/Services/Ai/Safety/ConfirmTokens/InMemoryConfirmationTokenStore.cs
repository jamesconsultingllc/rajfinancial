using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// In-process <see cref="IConfirmationTokenStore"/> backed by a
/// <see cref="ConcurrentDictionary{TKey,TValue}"/>. Permitted only in the
/// Development host environment — <c>AiOptionsValidator</c> rejects this
/// backend at startup outside Development.
/// </summary>
/// <remarks>
/// <para>
/// <b>Security:</b> only <see cref="ConfirmationTokenEntry.TokenSha256"/> is
/// stored — never the raw token. The raw token leaves the process exactly
/// once, as the return value of <see cref="IssueAsync"/>.
/// </para>
/// <para>
/// <b>Concurrency:</b> state-machine transitions use
/// <see cref="ConcurrentDictionary{TKey,TValue}.TryUpdate"/> which performs a
/// value-based CAS via <see cref="EqualityComparer{T}.Default"/> against the
/// previously-read <see cref="ConfirmationTokenEntry"/> snapshot (the entry is
/// a <c>record</c> with init-only properties; record value-equality compares all
/// fields). Any concurrent mutation of any field — state,
/// timestamps, payload — flips equality, so the racing update fails CAS and
/// surfaces as a transient retry rather than a silent overwrite.
/// </para>
/// </remarks>
internal sealed class InMemoryConfirmationTokenStore : IConfirmationTokenStore
{
    private readonly ConcurrentDictionary<string, ConfirmationTokenEntry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly IOptionsMonitor<AiOptions> _options;

    public InMemoryConfirmationTokenStore(
        TimeProvider timeProvider,
        IOptionsMonitor<AiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider;
        _options = options;
    }

    public Task<string> IssueAsync(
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
        ct.ThrowIfCancellationRequested();

        var rawTokenBytes = RandomNumberGenerator.GetBytes(32);
        var rawToken = Base64UrlEncode(rawTokenBytes);
        var tokenSha = ComputeSha256Hex(rawToken);
        var now = _timeProvider.GetUtcNow();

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

        if (!_entries.TryAdd(tokenSha, entry))
        {
            // 256 bits of entropy — collisions are not a real-world condition.
            // If the SHA256 of two different random tokens collides we have far
            // bigger problems than this one rejected issue.
            throw new InvalidOperationException("Confirmation token hash collision detected.");
        }

        return Task.FromResult(rawToken);
    }

    public Task<ConfirmTokenClaimResult> ClaimAsync(
        string rawToken,
        string callerSubjectHash,
        string presentedPayloadHashSha256,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(presentedPayloadHashSha256);
        ct.ThrowIfCancellationRequested();

        var tokenSha = ComputeSha256Hex(rawToken);
        if (!_entries.TryGetValue(tokenSha, out var current))
        {
            return Task.FromResult(ConfirmTokenClaimResult.NotFound());
        }

        // Caller-binding check FIRST. Cross-user replay must surface as the
        // generic "preview required" outcome (anti-enumeration); we deliberately
        // do not branch on TTL or state for the wrong caller.
        if (!string.Equals(current.CallerSubjectHash, callerSubjectHash, StringComparison.Ordinal))
        {
            return Task.FromResult(ConfirmTokenClaimResult.CallerMismatch());
        }

        // Idempotent replay: completed entries return their cached result
        // verbatim regardless of TTL — the operation already happened.
        if (current.State == ConfirmationTokenState.Completed)
        {
            if (!string.Equals(current.PayloadHashSha256, presentedPayloadHashSha256, StringComparison.Ordinal))
            {
                return Task.FromResult(ConfirmTokenClaimResult.HashMismatch());
            }
            return Task.FromResult(ConfirmTokenClaimResult.AlreadyCompleted(current));
        }

        var now = _timeProvider.GetUtcNow();
        if (now > current.ExpiresAt)
        {
            return Task.FromResult(ConfirmTokenClaimResult.Expired());
        }

        if (!string.Equals(current.PayloadHashSha256, presentedPayloadHashSha256, StringComparison.Ordinal))
        {
            return Task.FromResult(ConfirmTokenClaimResult.HashMismatch());
        }

        if (current.State == ConfirmationTokenState.InFlight)
        {
            var grace = _options.CurrentValue.Safety.Confirm.InFlightGrace;
            var inflightSince = current.InFlightSince ?? current.IssuedAt;
            if (now - inflightSince > grace)
            {
                return Task.FromResult(ConfirmTokenClaimResult.ExecutionIncomplete());
            }
            return Task.FromResult(ConfirmTokenClaimResult.InFlightResult());
        }

        // Issued → InFlight transition under CAS.
        var next = current with
        {
            State = ConfirmationTokenState.InFlight,
            InFlightSince = now,
        };
        if (!_entries.TryUpdate(tokenSha, next, current))
        {
            return Task.FromResult(ResolveLostCasOutcome(tokenSha));
        }

        return Task.FromResult(ConfirmTokenClaimResult.Granted(next));
    }

    /// <summary>
    /// Maps the post-race state observed after a lost Issued → InFlight CAS
    /// back to the public outcome the caller should see. Extracted from
    /// <see cref="ClaimAsync"/> so the cognitive complexity of that method
    /// stays under the project's analyzer threshold.
    /// </summary>
    private ConfirmTokenClaimResult ResolveLostCasOutcome(string tokenSha)
    {
        if (!_entries.TryGetValue(tokenSha, out var raced))
        {
            return ConfirmTokenClaimResult.NotFound();
        }

        return raced.State switch
        {
            ConfirmationTokenState.Completed => ConfirmTokenClaimResult.AlreadyCompleted(raced),
            // Issued: another caller abandoned back to Issued; surface as
            // InFlight so the caller retries through the public API rather
            // than re-entering ClaimAsync recursively.
            ConfirmationTokenState.Issued => ConfirmTokenClaimResult.InFlightResult(),
            _ => ConfirmTokenClaimResult.InFlightResult(),
        };
    }

    public Task CompleteAsync(
        string rawToken,
        string callerSubjectHash,
        string resultPayloadJson,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ArgumentNullException.ThrowIfNull(resultPayloadJson);
        ct.ThrowIfCancellationRequested();

        var tokenSha = ComputeSha256Hex(rawToken);
        if (!_entries.TryGetValue(tokenSha, out var current))
        {
            throw new InvalidOperationException("Confirmation token not found.");
        }
        if (!string.Equals(current.CallerSubjectHash, callerSubjectHash, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Confirmation token caller mismatch.");
        }
        if (current.State != ConfirmationTokenState.InFlight)
        {
            throw new InvalidOperationException(
                $"Confirmation token cannot be completed from state {current.State}; expected InFlight.");
        }

        var next = current with
        {
            State = ConfirmationTokenState.Completed,
            ResultPayloadJson = resultPayloadJson,
        };
        if (!_entries.TryUpdate(tokenSha, next, current))
        {
            // CompleteAsync requires a Granted claim that produced `current`.
            // Losing CAS at this point indicates a programmer error — concurrent
            // completion attempts on the same Granted claim, or a concurrent
            // Abandon — not a business outcome. Throw per the interface contract.
            throw new InvalidOperationException(
                "Confirmation token was modified concurrently; CompleteAsync must be called " +
                "exactly once per Granted claim.");
        }

        return Task.CompletedTask;
    }

    public Task AbandonAsync(
        string rawToken,
        string callerSubjectHash,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);
        ct.ThrowIfCancellationRequested();

        var tokenSha = ComputeSha256Hex(rawToken);
        if (!_entries.TryGetValue(tokenSha, out var current))
        {
            return Task.CompletedTask;
        }
        if (!string.Equals(current.CallerSubjectHash, callerSubjectHash, StringComparison.Ordinal))
        {
            // Cross-user abandon is a no-op; we do not surface an enumeration
            // signal here either.
            return Task.CompletedTask;
        }
        if (current.State != ConfirmationTokenState.InFlight)
        {
            return Task.CompletedTask;
        }

        var next = current with
        {
            State = ConfirmationTokenState.Issued,
            InFlightSince = null,
        };
        // Lost CAS is tolerable: another transition (e.g., CompleteAsync) won.
        _entries.TryUpdate(tokenSha, next, current);
        return Task.CompletedTask;
    }

    public Task<long> CleanupExpiredAsync(DateTimeOffset olderThan, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        long deleted = 0;
        // ConcurrentDictionary supports safe iteration alongside concurrent
        // mutation: the snapshot may be slightly stale (a concurrent Issue may
        // not be visible, a concurrent Abandon may flip a row's State after
        // we evaluate it), but ICollection<KeyValuePair<,>>.Remove(kvp) on a
        // ConcurrentDictionary atomically removes the entry only when both
        // the key matches AND the stored value is value-equal to the captured
        // value (per EqualityComparer<TValue>.Default — for the
        // ConfirmationTokenEntry record this is a structural field-by-field
        // comparison, not reference identity). A racing IssueAsync that lands
        // a NEW entry under the same hash before our Remove produces a
        // different ConfirmationTokenEntry instance (different ExpiresAt,
        // State, etc.), so value-equality fails and the new entry is
        // preserved. Cleanup is best-effort by contract, so a miss is
        // tolerable; the next sweep will reap it.
        foreach (var kvp in _entries)
        {
            ct.ThrowIfCancellationRequested();
            if (kvp.Value.ExpiresAt >= olderThan)
            {
                continue;
            }

            if (((ICollection<KeyValuePair<string, ConfirmationTokenEntry>>)_entries).Remove(kvp))
            {
                deleted++;
            }
        }

        return Task.FromResult(deleted);
    }

    private static string ComputeSha256Hex(string input)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(input);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
    {
        var b64 = Convert.ToBase64String(bytes);
        return b64.Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }
}
