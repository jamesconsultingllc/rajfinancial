using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// End-to-end synthetic test of <see cref="AiConfirmFunction"/> against the
/// real <see cref="ConfirmationTokenIssuer"/> + <see cref="InMemoryConfirmationTokenStore"/>
/// + <see cref="FakeTimeProvider"/> graph (B2 PR-D2 — AB#669).
/// </summary>
/// <remarks>
/// Uses <see cref="SyntheticAiHost"/> from PR-E. Exercises the same lifecycle
/// the production composition runs: model issues preview-tool call → store
/// row persists → model returns to Confirm tool → AiConfirmFunction claims
/// the row → either invokes the inner write or rejects.
/// </remarks>
[Collection(AiTestCollections.ToolTelemetry)]
public class ConfirmExecutorEndToEndTests
{
    private const string CallerHash = "synthetic-caller-hash-32-chars-12345";
    private const string EntityId = "ent-42";

    private static ClaimsPrincipal EntityPrincipal(string entityId = EntityId) =>
        new(new ClaimsIdentity([new Claim(AiSafetyClaimTypes.EntityId, entityId)], "Test"));

    /// <summary>
    /// Builds a Confirm-kind descriptor + an inner AIFunction that records
    /// each invocation. Used by the end-to-end tests to wire AiConfirmFunction
    /// against the real store.
    /// </summary>
    private static (AiConfirmFunction Fn, Action AssertInvokedOnce, Func<int> InvocationCount) BuildExecutor(
        IConfirmationTokenStore store)
    {
        var invocations = 0;
        var inner = AIFunctionFactory.Create(
            (string entityId, string newName) =>
            {
                invocations++;
                return new { Applied = true, NewName = newName };
            },
            name: SyntheticTools.ConfirmUpdateAssetName,
            description: "Synthetic Confirm tool — applies a deferred update.");

        var descriptor = new AiToolDescriptor(
            SyntheticTools.Scope,
            SyntheticTools.ConfirmUpdateAssetName,
            _ => inner,
            AiToolKind.Confirm,
            EntityScopeRequirement.RequiresEntityClaim);

        var fn = new AiConfirmFunction(inner, descriptor, SyntheticTools.PreviewUpdateAssetName, store, NullLogger<AiConfirmFunction>.Instance);
        return (fn, () => invocations.Should().Be(1), () => invocations);
    }

    private static AIFunctionArguments ConfirmArgs(SyntheticAiHost host, AiPreview preview) =>
        // Args MUST be byte-canonical-equivalent (sans security keys) to the
        // canonical form of AiPreview.Payload — AiConfirmFunction
        // re-canonicalizes the presented args at confirm time and rejects on
        // mismatch (round 6 payload-binding fix). The issuer canonicalizes
        // SyntheticPreviewPayload via JsonSerializerDefaults.Web, which
        // produces camelCase keys "entityId" and "newName"; mirror that here.
        host.CreateArguments(
            (AiConfirmArgumentNames.ConfirmationToken, preview.ConfirmationToken),
            (AiConfirmArgumentNames.PayloadHash, preview.PayloadHashSha256),
            ("entityId", EntityId),
            ("newName", "after"));

    // (a) First-call Granted: inner runs once, store transitions to Completed.
    [Fact]
    public async Task IssueThenClaim_FirstCall_Granted_InnerInvokedOnce_Completed()
    {
        using var host = SyntheticAiHost.Create();
        using var _ = host.SignIn(EntityPrincipal(), CallerHash);
        var previewDesc = SyntheticTools.BuildPreviewUpdateAssetDescriptor(SyntheticTools.BuildPreviewUpdateAssetFunction());
        var preview = await host.Issuer.IssueAsync(
            previewDesc,
            new SyntheticPreviewPayload { EntityId = EntityId, NewName = "after" },
            CallerHash, EntityId, CancellationToken.None);
        var (fn, _, invocations) = BuildExecutor(host.Store);

        var result = await fn.InvokeAsync(ConfirmArgs(host, preview), CancellationToken.None);

        invocations().Should().Be(1);
        result.Should().NotBeNull();
        // Second claim should report AlreadyCompleted now (store row is in Completed state).
        var replay = await host.Store.ClaimAsync(preview.ConfirmationToken, CallerHash, preview.PayloadHashSha256, CancellationToken.None);
        replay.Outcome.Should().Be(ConfirmTokenClaimKind.AlreadyCompleted);
    }

    // (b) Idempotent replay: second call returns cached payload, inner NOT re-run.
    [Fact]
    public async Task IssueThenClaimTwice_SecondCall_AlreadyCompleted_NoInnerReplay_CachedReturned()
    {
        using var host = SyntheticAiHost.Create();
        using var _ = host.SignIn(EntityPrincipal(), CallerHash);
        var previewDesc = SyntheticTools.BuildPreviewUpdateAssetDescriptor(SyntheticTools.BuildPreviewUpdateAssetFunction());
        var preview = await host.Issuer.IssueAsync(
            previewDesc,
            new SyntheticPreviewPayload { EntityId = EntityId, NewName = "after" },
            CallerHash, EntityId, CancellationToken.None);
        var (fn, _, invocations) = BuildExecutor(host.Store);

        await fn.InvokeAsync(ConfirmArgs(host, preview), CancellationToken.None);
        var first = invocations();
        var replay = await fn.InvokeAsync(ConfirmArgs(host, preview), CancellationToken.None);

        invocations().Should().Be(first, "inner must NOT execute on idempotent replay");
        replay.Should().BeOfType<System.Text.Json.JsonElement>();
    }

    // (c) CallerMismatch → anti-enum generic code.
    [Fact]
    public async Task IssueThenClaim_DifferentCaller_AntiEnum_GenericCode()
    {
        using var host = SyntheticAiHost.Create();
        var previewDesc = SyntheticTools.BuildPreviewUpdateAssetDescriptor(SyntheticTools.BuildPreviewUpdateAssetFunction());

        AiPreview preview;
        using (host.SignIn(EntityPrincipal(), CallerHash))
        {
            preview = await host.Issuer.IssueAsync(
                previewDesc,
                new SyntheticPreviewPayload { EntityId = EntityId, NewName = "after" },
                CallerHash, EntityId, CancellationToken.None);
        }

        // Switch to a different caller hash for the confirm.
        using var _ = host.SignIn(EntityPrincipal(), "different-caller-hash-32-chars-9999");
        var (fn, _, invocations) = BuildExecutor(host.Store);

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(ConfirmArgs(host, preview), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        invocations().Should().Be(0);
    }

    // (d) Tampered payload hash → anti-enum generic code.
    [Fact]
    public async Task IssueThenClaim_TamperedPayloadHash_AntiEnum_GenericCode()
    {
        using var host = SyntheticAiHost.Create();
        using var _ = host.SignIn(EntityPrincipal(), CallerHash);
        var previewDesc = SyntheticTools.BuildPreviewUpdateAssetDescriptor(SyntheticTools.BuildPreviewUpdateAssetFunction());
        var preview = await host.Issuer.IssueAsync(
            previewDesc,
            new SyntheticPreviewPayload { EntityId = EntityId, NewName = "after" },
            CallerHash, EntityId, CancellationToken.None);
        var (fn, _, invocations) = BuildExecutor(host.Store);

        var tamperedArgs = host.CreateArguments(
            (AiConfirmArgumentNames.ConfirmationToken, preview.ConfirmationToken),
            (AiConfirmArgumentNames.PayloadHash, "deadbeef-not-the-real-hash"),
            ("entity_id", EntityId),
            ("newName", "after"));

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(tamperedArgs, CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        invocations().Should().Be(0);
    }

    // (e) TTL expiry — fake clock past TTL → token-expired.
    [Fact]
    public async Task IssueThenAdvanceClockPastTtl_Claim_TokenExpired()
    {
        using var host = SyntheticAiHost.Create();
        using var _ = host.SignIn(EntityPrincipal(), CallerHash);
        var previewDesc = SyntheticTools.BuildPreviewUpdateAssetDescriptor(SyntheticTools.BuildPreviewUpdateAssetFunction());
        var preview = await host.Issuer.IssueAsync(
            previewDesc,
            new SyntheticPreviewPayload { EntityId = EntityId, NewName = "after" },
            CallerHash, EntityId, CancellationToken.None);

        // Advance fake clock past the TTL (default in AiOptions.Safety.Confirm.Ttl is 5 min).
        host.TimeProvider.Advance(TimeSpan.FromHours(1));

        var (fn, _, invocations) = BuildExecutor(host.Store);

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(ConfirmArgs(host, preview), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.ConfirmTokenExpired);
        invocations().Should().Be(0);
    }
}
