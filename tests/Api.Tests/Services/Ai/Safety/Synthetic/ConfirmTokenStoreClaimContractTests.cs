using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// Scenario (c) — <see cref="IConfirmationTokenStore.ClaimAsync"/> contract
/// for tokens that were never issued (and the optional cross-user replay
/// path). Direct against <see cref="InMemoryConfirmationTokenStore"/> via
/// <see cref="SyntheticAiHost"/> — no AI request context, no chat client.
/// </summary>
/// <remarks>
/// Pins the anti-enumeration rule: an unknown raw token MUST surface as
/// <see cref="ConfirmTokenClaimKind.NotFound"/> (not
/// <see cref="ConfirmTokenClaimKind.HashMismatch"/> /
/// <see cref="ConfirmTokenClaimKind.CallerMismatch"/>) so attackers cannot
/// distinguish "no such token" from "wrong payload" by error code.
/// </remarks>
public class ConfirmTokenStoreClaimContractTests
{
    private const string CallerHash = "synthetic-caller-hash-32-chars-12345";
    private const string OtherCallerHash = "synthetic-other-hash-32-chars-12345";

    [Fact]
    public async Task ClaimAsync_for_never_issued_token_returns_NotFound()
    {
        using var host = SyntheticAiHost.Create();

        // Generate a plausible-looking raw token (base64url-encoded 256 bits) for
        // realism in the test fixture. The store itself only enforces non-null/
        // non-whitespace on `rawToken` — it does NOT validate token shape — so the
        // anti-enumeration contract relies purely on the SHA256 lookup miss path:
        // any value that is not the SHA256 of an issued row MUST resolve to NotFound.
        var rawToken = Convert.ToBase64String(new byte[32])
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        var result = await host.Store.ClaimAsync(
            rawToken,
            CallerHash,
            presentedPayloadHashSha256: "0000000000000000000000000000000000000000000000000000000000000000",
            CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
        result.Entry.Should().BeNull();
    }

    [Fact]
    public async Task ClaimAsync_with_wrong_caller_hash_returns_CallerMismatch()
    {
        // Optional second test (per the v2.2 plan §4(c)). Confirms the
        // caller-binding check fires BEFORE TTL/payload checks even on a
        // legitimately-issued row — preventing cross-user replay regardless
        // of whether the attacker happens to hold the correct payload.
        using var host = SyntheticAiHost.Create();
        var descriptor = SyntheticTools.BuildPreviewUpdateAssetDescriptor(
            SyntheticTools.BuildPreviewUpdateAssetFunction());

        var preview = await host.Issuer.IssueAsync(
            descriptor,
            new SyntheticPreviewPayload { EntityId = "ent-1", NewName = "after" },
            CallerHash,
            entityId: "ent-1",
            CancellationToken.None);

        var result = await host.Store.ClaimAsync(
            preview.ConfirmationToken,
            OtherCallerHash, // legitimate token, wrong caller
            preview.PayloadHashSha256,
            CancellationToken.None);

        result.Outcome.Should().Be(ConfirmTokenClaimKind.CallerMismatch);
        result.Entry.Should().BeNull();
    }
}
