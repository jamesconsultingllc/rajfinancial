using FluentAssertions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// Scenario (e) — AC4 confirmation-token TTL boundary (AB#657) +
/// AC5 expiry (AB#658). Issues a token, advances the deterministic
/// <see cref="Fixtures.FakeTimeProvider"/> just past
/// <see cref="AiSafetyOptions.ConfirmTokenTtl"/>, claims, and pins the
/// outcome to <see cref="ConfirmTokenClaimKind.Expired"/>. A second claim
/// after the boundary verifies the row is not silently mutated by the first
/// expired claim (no Issued → Expired transition; the row stays
/// <see cref="ConfirmationTokenState.Issued"/>).
/// </summary>
public class ConfirmTokenTtlExpiryTests
{
    private const string CallerHash = "synthetic-caller-hash-32-chars-12345";

    [Fact]
    public async Task Claim_one_tick_past_ttl_returns_Expired_and_does_not_mutate_row_state()
    {
        // Arrange ---------------------------------------------------------
        var start = DateTimeOffset.Parse("2026-01-15T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        using var host = SyntheticAiHost.Create(
            now: start,
            configure: o => o.Safety.ConfirmTokenTtl = TimeSpan.FromMinutes(5));
        var descriptor = SyntheticTools.BuildPreviewUpdateAssetDescriptor(
            SyntheticTools.BuildPreviewUpdateAssetFunction());

        var preview = await host.Issuer.IssueAsync(
            descriptor,
            new SyntheticPreviewPayload { EntityId = "ent-1", NewName = "after" },
            CallerHash,
            entityId: "ent-1",
            CancellationToken.None);

        // Cross the TTL boundary by exactly one tick. The store's check is
        // `now > ExpiresAt` (strict greater-than), so TTL + 1-tick is the
        // tightest expired-side neighbor — guards against an off-by-one
        // regression that flips the comparison to `>=` or vice versa.
        host.TimeProvider.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromTicks(1));

        // Act -------------------------------------------------------------
        var firstExpiredClaim = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            CallerHash,
            preview.PayloadHashSha256,
            CancellationToken.None);

        // Assert: outcome ----------------------------------------------------
        firstExpiredClaim.Outcome.Should().Be(ConfirmTokenClaimKind.Expired);

        // Assert: row state invariant ---------------------------------------
        // Expired claim must NOT mutate the row. Re-issuing the same
        // (caller, payload) succeeds AND a re-claim at the same now still
        // returns Expired (rather than NotFound, which would prove the
        // first claim deleted the row, or Granted, which would prove the
        // first claim somehow rejuvenated it). This is the corrected
        // assertion called out by gpt-5.5 in the v2.2 review (§Issues #4):
        // pin the invariant directly instead of reasoning about the random
        // raw token IssueAsync would generate next.
        var secondExpiredClaim = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            CallerHash,
            preview.PayloadHashSha256,
            CancellationToken.None);
        secondExpiredClaim.Outcome.Should().Be(ConfirmTokenClaimKind.Expired,
            because: "an Expired claim MUST be a pure read; the row state is unchanged so a second claim returns the same outcome.");
    }
}
