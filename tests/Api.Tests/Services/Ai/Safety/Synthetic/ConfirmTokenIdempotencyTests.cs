using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// Scenario (d) — AC5 confirm-token idempotent replay (AB#658).
/// Issue → Claim (Granted) → Complete → second Claim returns
/// <see cref="ConfirmTokenClaimKind.AlreadyCompleted"/> carrying the cached
/// <c>ResultPayloadJson</c> verbatim. Plus the positive baseline that an
/// unclaimed token transitions Issued → Granted on first claim.
/// </summary>
/// <remarks>
/// <para>
/// <b>Direct issuer/store invocation:</b> bypasses the registry and
/// <see cref="Safety.SafetyAIFunction"/> wrapper because the AC5 contract is
/// owned by <see cref="ConfirmationTokenIssuer"/> + <see cref="IConfirmationTokenStore"/>.
/// The synthetic <c>preview_update_asset</c> descriptor exists only to
/// satisfy <see cref="ConfirmationTokenIssuer"/>'s descriptor-validation gate.
/// </para>
/// </remarks>
public class ConfirmTokenIdempotencyTests
{
    private const string CallerHash = "synthetic-caller-hash-32-chars-12345";
    private const string ResultJson = "{\"applied\":true,\"newName\":\"after\"}";

    [Fact]
    public async Task Issue_then_Claim_then_Complete_then_replay_returns_AlreadyCompleted_with_cached_result()
    {
        using var host = SyntheticAiHost.Create();
        var descriptor = SyntheticTools.BuildPreviewUpdateAssetDescriptor(
            SyntheticTools.BuildPreviewUpdateAssetFunction());

        var preview = await host.Issuer.IssueAsync(
            descriptor,
            new SyntheticPreviewPayload { EntityId = "ent-42", NewName = "after" },
            CallerHash,
            entityId: "ent-42",
            CancellationToken.None);

        // First claim: Issued → InFlight, outcome Granted.
        var firstClaim = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            CallerHash,
            preview.PayloadHashSha256,
            CancellationToken.None);
        firstClaim.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
        firstClaim.Entry.Should().NotBeNull();

        // Caller's tool body completes; mark the row Completed with the cached result.
        await host.Store.CompleteAsync(
            preview.ConfirmationToken,
            CallerHash,
            ResultJson,
            CancellationToken.None);

        // Second claim of the same (caller, payload) tuple: idempotent replay.
        var replay = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            CallerHash,
            preview.PayloadHashSha256,
            CancellationToken.None);

        replay.Outcome.Should().Be(ConfirmTokenClaimKind.AlreadyCompleted);
        replay.Entry.Should().NotBeNull();
        replay.Entry!.ResultPayloadJson.Should().Be(ResultJson,
            because: "AC5 mandates verbatim cached-result return on idempotent replay so callers cannot observe a re-execution.");
    }

    [Fact]
    public async Task Issue_then_first_claim_returns_Granted_and_transitions_to_InFlight()
    {
        // Positive baseline. The transition under test is the same Issued →
        // InFlight CAS that scenario (d) chains into Complete; pinning it
        // separately catches a regression where the first claim short-
        // circuits to AlreadyCompleted (state-machine bug) before any
        // CompleteAsync call.
        using var host = SyntheticAiHost.Create();
        var descriptor = SyntheticTools.BuildPreviewUpdateAssetDescriptor(
            SyntheticTools.BuildPreviewUpdateAssetFunction());

        var preview = await host.Issuer.IssueAsync(
            descriptor,
            new SyntheticPreviewPayload { EntityId = "ent-7", NewName = "n" },
            CallerHash,
            entityId: "ent-7",
            CancellationToken.None);

        var claim = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            CallerHash,
            preview.PayloadHashSha256,
            CancellationToken.None);

        claim.Outcome.Should().Be(ConfirmTokenClaimKind.Granted);
        claim.Entry.Should().NotBeNull();
        claim.Entry!.State.Should().Be(ConfirmationTokenState.InFlight);
    }
}
