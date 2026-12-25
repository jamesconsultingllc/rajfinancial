using AwesomeAssertions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Unit tests for <see cref="InMemoryConfirmationTokenStore"/>. The store is
/// the Development-only backing for the confirmation-token state machine
/// (Issued → InFlight → Completed). These tests exercise every claim outcome
/// in <see cref="ConfirmTokenClaimKind"/> plus the CAS-throw and CAS-noop
/// contracts on Complete/Abandon.
/// </summary>
public class InMemoryConfirmationTokenStoreTests
{
    private const string Caller = "caller-sha-1";
    private const string OtherCaller = "caller-sha-2";
    private const string Scope = "assets";
    private const string ToolName = "create_asset";
    private const string PayloadHash = "payload-hash-1";
    private const string OtherPayloadHash = "payload-hash-2";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task IssueAsync_ReturnsUniqueRawTokens_AcrossCalls()
    {
        var store = CreateStore(out _);

        var t1 = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, entityId: null, DefaultTtl, CancellationToken.None);
        var t2 = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, entityId: null, DefaultTtl, CancellationToken.None);

        t1.Should().NotBeNullOrWhiteSpace();
        t2.Should().NotBeNullOrWhiteSpace();
        t1.Should().NotBe(t2);
    }

    [Fact]
    public async Task ClaimAsync_HappyPath_ReturnsGranted_AndTransitionsToInFlight()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        var result = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
        result.Entry.Should().NotBeNull();
        result.Entry!.State.Should().Be(ConfirmationTokenState.InFlight);
        result.Entry.InFlightSince.Should().NotBeNull();
    }

    [Fact]
    public async Task ClaimAsync_UnknownToken_ReturnsNotFound()
    {
        var store = CreateStore(out _);
        // 32 random bytes base64url-encoded ≈ 43 chars; arbitrary bogus value.
        var bogus = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        var result = await store.ClaimAsync(bogus, Caller, PayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
    }

    [Fact]
    public async Task ClaimAsync_CallerMismatch_ReturnsCallerMismatch_AndDoesNotTransition()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        var result = await store.ClaimAsync(raw, OtherCaller, PayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.CallerMismatch);

        // Original caller can still claim — state remained Issued.
        var followup = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        followup.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
    }

    [Fact]
    public async Task ClaimAsync_HashMismatch_ReturnsHashMismatch()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        var result = await store.ClaimAsync(raw, Caller, OtherPayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.HashMismatch);
    }

    [Fact]
    public async Task ClaimAsync_AfterTtl_ReturnsExpired()
    {
        var store = CreateStore(out var time);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        time.Advance(DefaultTtl + TimeSpan.FromSeconds(1));

        var result = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.Expired);
    }

    [Fact]
    public async Task ClaimAsync_AfterTtl_ReturnsExpired_EvenWhenSubsequentIssueAsyncRuns()
    {
        // Regression: a prior implementation evicted Issued/InFlight rows past
        // TTL on every IssueAsync, so a second caller's IssueAsync racing
        // between expiry and claim could turn the legitimate Expired outcome
        // into NotFound and break the store's discrimination contract.
        var store = CreateStore(out var time);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        time.Advance(DefaultTtl + TimeSpan.FromSeconds(1));

#pragma warning disable S125 // Explanatory narrative comment; not commented-out code.
        // Another caller (distinct payload hash) issues their own token;
        // this must NOT evict the first caller's expired row.
#pragma warning restore S125
        await store.IssueAsync(OtherCaller, Scope, ToolName, OtherPayloadHash, null, DefaultTtl, CancellationToken.None);

        var result = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.Expired);
    }

    [Fact]
    public async Task ClaimAsync_InFlightWithinGrace_ReturnsInFlight_OnSecondClaim()
    {
        var store = CreateStore(out var time);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        var first = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        first.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);

        // Within default 30s grace window.
        time.Advance(TimeSpan.FromSeconds(5));

        var second = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        second.Outcome.Should().Be(ConfirmTokenClaimKind.InFlight);
    }

    [Fact]
    public async Task ClaimAsync_InFlightPastGrace_ReturnsExecutionIncomplete()
    {
        var store = CreateStore(out var time);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        // Default InFlightGrace = 30s; advance well past it but stay within TTL.
        time.Advance(TimeSpan.FromSeconds(45));

        var second = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        second.Outcome.Should().Be(ConfirmTokenClaimKind.ExecutionIncomplete);
    }

    [Fact]
    public async Task ClaimAsync_AfterCompleted_ReturnsAlreadyCompleted_WithCachedResult()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        await store.CompleteAsync(raw, Caller, "{\"id\":\"abc\"}", CancellationToken.None);

        var replay = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        replay.Outcome.Should().Be(ConfirmTokenClaimKind.AlreadyCompleted);
        replay.Entry.Should().NotBeNull();
        replay.Entry!.ResultPayloadJson.Should().Be("{\"id\":\"abc\"}");
    }

    [Fact]
    public async Task ClaimAsync_CompletedBeyondTtl_StillReturnsAlreadyCompleted()
    {
        // Idempotent replay returns the cached result regardless of TTL —
        // the operation already happened and must remain replayable.
        var store = CreateStore(out var time);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        await store.CompleteAsync(raw, Caller, "{\"ok\":true}", CancellationToken.None);

        time.Advance(DefaultTtl + TimeSpan.FromMinutes(10));

        var replay = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        replay.Outcome.Should().Be(ConfirmTokenClaimKind.AlreadyCompleted);
    }

    [Fact]
    public async Task ClaimAsync_CompletedHashMismatch_ReturnsHashMismatch()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        await store.CompleteAsync(raw, Caller, "{\"ok\":true}", CancellationToken.None);

        var replay = await store.ClaimAsync(raw, Caller, OtherPayloadHash, CancellationToken.None);

        replay.Outcome.Should().Be(ConfirmTokenClaimKind.HashMismatch);
    }

    [Fact]
    public async Task CompleteAsync_FromIssuedState_Throws()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        Func<Task> act = () => store.CompleteAsync(raw, Caller, "{}", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*expected InFlight*");
    }

    [Fact]
    public async Task CompleteAsync_UnknownToken_Throws()
    {
        var store = CreateStore(out _);
        var bogus = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

        Func<Task> act = () => store.CompleteAsync(bogus, Caller, "{}", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not found*");
    }

    [Fact]
    public async Task CompleteAsync_CallerMismatch_Throws()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        Func<Task> act = () => store.CompleteAsync(raw, OtherCaller, "{}", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*caller mismatch*");
    }

    [Fact]
    public async Task AbandonAsync_FromInFlight_RevertsToIssued_AndAllowsReclaim()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        await store.AbandonAsync(raw, Caller, CancellationToken.None);

        // Reclaim should succeed (token back in Issued state).
        var replay = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        replay.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
    }

    [Fact]
    public async Task AbandonAsync_FromIssuedState_IsNoOp()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        // Should not throw.
        await store.AbandonAsync(raw, Caller, CancellationToken.None);

        var claim = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        claim.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
    }

    [Fact]
    public async Task AbandonAsync_UnknownToken_IsNoOp()
    {
        var store = CreateStore(out _);
        var bogus = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

        var act = async () => await store.AbandonAsync(bogus, Caller, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task AbandonAsync_CrossCaller_IsNoOp()
    {
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);
        await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);

        // Wrong caller: silent no-op (anti-enumeration).
        await store.AbandonAsync(raw, OtherCaller, CancellationToken.None);

        // Original caller's InFlight state should be intact.
        var replay = await store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None);
        replay.Outcome.Should().Be(ConfirmTokenClaimKind.InFlight);
    }

    [Fact]
    public async Task IssueAsync_NonPositiveTtl_Throws()
    {
        var store = CreateStore(out _);

        Func<Task> act = () => store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, TimeSpan.Zero, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ClaimAsync_ConcurrentClaims_ExactlyOneGranted_RestRaceMappedConsistently()
    {
        // Drives the lost-CAS branch in ClaimAsync via parallel contention.
        // Only one caller can win the Issued → InFlight CAS; every other
        // caller MUST observe a defined outcome (InFlight, AlreadyCompleted,
        // or — if Complete races — InFlight). NotFound is unreachable here
        // because the entry exists; Granted must occur exactly once.
        var store = CreateStore(out _);
        var raw = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, DefaultTtl, CancellationToken.None);

        const int parallelism = 32;
        var tasks = Enumerable.Range(0, parallelism)
            .Select(_ => Task.Run(() => store.ClaimAsync(raw, Caller, PayloadHash, CancellationToken.None)))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        results.Count(r => r.Outcome == ConfirmTokenClaimKind.Granted).Should().Be(1);
        results.Where(r => r.Outcome != ConfirmTokenClaimKind.Granted)
            .Should()
            .OnlyContain(r => r.Outcome == ConfirmTokenClaimKind.InFlight
                          || r.Outcome == ConfirmTokenClaimKind.AlreadyCompleted);
    }

    [Fact]
    public async Task CleanupExpiredAsync_RemovesOnlyEntriesWithExpiresAtOlderThanCutoff()
    {
        var store = CreateStore(out var time);
        var rawExpired = await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, TimeSpan.FromMinutes(1), CancellationToken.None);
        var rawAlive = await store.IssueAsync(Caller, Scope, ToolName, OtherPayloadHash, null, TimeSpan.FromMinutes(10), CancellationToken.None);

        time.Advance(TimeSpan.FromMinutes(5));

        var deleted = await store.CleanupExpiredAsync(time.GetUtcNow(), CancellationToken.None);

        deleted.Should().Be(1);
        // Surviving entry remains claimable; deleted entry returns NotFound.
        var aliveResult = await store.ClaimAsync(rawAlive, Caller, OtherPayloadHash, CancellationToken.None);
        aliveResult.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
        var deadResult = await store.ClaimAsync(rawExpired, Caller, PayloadHash, CancellationToken.None);
        deadResult.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
    }

    [Fact]
    public async Task CleanupExpiredAsync_NoExpiredEntries_ReturnsZero()
    {
        var store = CreateStore(out var time);
        await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, TimeSpan.FromMinutes(10), CancellationToken.None);

        var deleted = await store.CleanupExpiredAsync(time.GetUtcNow(), CancellationToken.None);

        deleted.Should().Be(0);
    }

    [Fact]
    public async Task CleanupExpiredAsync_EmptyStore_ReturnsZero()
    {
        var store = CreateStore(out var time);

        var deleted = await store.CleanupExpiredAsync(time.GetUtcNow(), CancellationToken.None);

        deleted.Should().Be(0);
    }

    [Fact]
    public async Task CleanupExpiredAsync_PropagatesCancellation()
    {
        var store = CreateStore(out var time);
        await store.IssueAsync(Caller, Scope, ToolName, PayloadHash, null, TimeSpan.FromMinutes(1), CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(5));

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = async () => await store.CleanupExpiredAsync(time.GetUtcNow(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static InMemoryConfirmationTokenStore CreateStore(out FakeTimeProvider time)
    {
        time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var options = new AiOptions
        {
            Safety =
            {
                Confirm =
                {
                    InFlightGrace = TimeSpan.FromSeconds(30),
                    Storage = { Type = AiConfirmTokenStorageType.InMemory },
                },
            },
        };
        return new InMemoryConfirmationTokenStore(time, new TestOptionsMonitor(options));
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    private sealed class TestOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<AiOptions, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
