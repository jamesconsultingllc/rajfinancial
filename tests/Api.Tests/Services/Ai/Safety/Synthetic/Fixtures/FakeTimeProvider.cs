namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Deterministic <see cref="TimeProvider"/> for AI safety synthetic tests
/// (PR-E / AB#660). Shared across the synthetic-test fixtures (TTL-expiry,
/// idempotency, issuer time-bounded behavior).
/// </summary>
/// <remarks>
/// Intentionally a duplicate of the nested <c>FakeTimeProvider</c> classes in
/// <c>InMemoryConfirmationTokenStoreTests</c> and
/// <c>ConfirmationTokenIssuerTests</c>. PR-E is scoped to test additions only;
/// promoting the nested copies into a single shared type would touch unrelated
/// test files and is deferred to a follow-up. The primary-constructor
/// signature mirrors the originals so a future consolidation needs only a
/// <c>using</c> change at each call site, never a constructor rewrite.
/// </remarks>
internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}
