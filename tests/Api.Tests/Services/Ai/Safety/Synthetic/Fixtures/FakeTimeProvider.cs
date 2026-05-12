namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Deterministic <see cref="TimeProvider"/> for AI safety synthetic tests
/// (PR-E / AB#660). Promoted from the nested
/// <c>FakeTimeProvider</c> in <c>InMemoryConfirmationTokenStoreTests</c> so it
/// can be shared across the synthetic-test fixtures (TTL-expiry, idempotency,
/// issuer time-bounded behavior).
/// </summary>
/// <remarks>
/// Primary-constructor signature is preserved verbatim from the original
/// nested class — every existing call site (today only
/// <c>InMemoryConfirmationTokenStoreTests</c>) only needs a <c>using</c>
/// change, never a constructor rewrite.
/// </remarks>
internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}
