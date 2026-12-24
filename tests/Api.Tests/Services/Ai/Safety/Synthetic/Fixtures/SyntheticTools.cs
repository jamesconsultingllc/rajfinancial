using System.Text.Json;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Test-only AI tool descriptors + their <see cref="AIFunction"/> delegates,
/// shared across synthetic-test scenarios (PR-E / AB#660).
/// </summary>
/// <remarks>
/// <para>
/// These tools are NEVER registered in production DI. They live in the
/// <see cref="AiToolScopes.Diagnostics"/> scope (the only scope reserved for
/// non-production tools per <c>AiToolScopes.Diagnostics</c>'s remarks).
/// </para>
/// <para>
/// <b>Why two tools, not three:</b> per the v2.2 plan §3.1 (and the
/// re-review notes), there is no synthetic <c>Confirm</c> tool — scenarios
/// (c)/(d)/(e) exercise <see cref="ConfirmTokens.IConfirmationTokenStore"/>
/// and <see cref="ConfirmTokens.IConfirmationTokenIssuer"/> directly. The
/// <c>preview_update_asset</c> descriptor exists only to satisfy
/// <see cref="ConfirmTokens.ConfirmationTokenIssuer"/>'s descriptor-validation
/// (it requires <c>Kind=WritePreview</c> + non-null <c>ConfirmToolName</c> +
/// non-null <c>PreviewPayloadType</c>); its <see cref="AIFunction"/>
/// delegate is never invoked in (d)/(e), so it is implemented as a fail-loud
/// throw so any accidental dispatch is caught by the test runner.
/// </para>
/// </remarks>
internal static class SyntheticTools
{
    /// <summary>The shared scope for every synthetic tool.</summary>
    internal const string Scope = AiToolScopes.Diagnostics;

    internal const string ListHouseholdAssetsName = "synthetic_list_household_assets";
    internal const string PreviewUpdateAssetName = "synthetic_preview_update_asset";
    internal const string ConfirmUpdateAssetName = "synthetic_confirm_update_asset";

    /// <summary>
    /// Number of times <see cref="BuildListHouseholdAssetsFunction"/>'s inner
    /// delegate has been invoked since the last reset. Scenario (a) asserts
    /// that the inner delegate is NEVER reached when the safety wrapper
    /// rejects.
    /// </summary>
    internal static int ListHouseholdAssetsInvocationCount { get; private set; }

    /// <summary>
    /// Resets the call counters between tests. Call from a test's Arrange
    /// block (no shared xUnit fixture; tests within the same class run
    /// serially when using a Collection).
    /// </summary>
    internal static void ResetCounters()
    {
        ListHouseholdAssetsInvocationCount = 0;
    }

    /// <summary>
    /// <see cref="AiToolKind.Read"/> + <see cref="EntityScopeRequirement.RequiresHouseholdClaim"/>.
    /// Returns a deterministic asset list. Used by scenario (a) — both the
    /// rejection case (must NOT invoke this delegate) and the positive
    /// baseline (must invoke exactly once).
    /// </summary>
    internal static AIFunction BuildListHouseholdAssetsFunction()
    {
        return AIFunctionFactory.Create(
            (string? household_id) =>
            {
                ListHouseholdAssetsInvocationCount++;
                return new[]
                {
                    new { Id = "asset-1", Name = "Synthetic Asset", HouseholdId = household_id ?? "hh-1" },
                };
            },
            name: ListHouseholdAssetsName,
            description: "Synthetic Read tool — lists assets for the caller's household.");
    }

    internal static AiToolDescriptor BuildListHouseholdAssetsDescriptor(AIFunction fn) =>
        new(Scope, ListHouseholdAssetsName, _ => fn, AiToolKind.Read, EntityScopeRequirement.RequiresHouseholdClaim);

    /// <summary>
    /// <see cref="AiToolKind.WritePreview"/> + <see cref="EntityScopeRequirement.RequiresEntityClaim"/>.
    /// Used by scenarios (d) and (e). The delegate is fail-loud because
    /// (d)/(e) call <see cref="ConfirmTokens.IConfirmationTokenIssuer.IssueAsync"/>
    /// directly — the descriptor itself is the only thing those scenarios
    /// need.
    /// </summary>
    internal static AIFunction BuildPreviewUpdateAssetFunction()
    {
        // Explicit Func<,,> ascription: a throw-only lambda has no inferable
        // return type, so the AIFunctionFactory.Create overload resolution
        // fails (CS8917). Returning SyntheticPreviewPayload also matches the
        // descriptor's PreviewPayloadType so any future test that does invoke
        // the delegate sees a coherent signature.
        Func<string, string, SyntheticPreviewPayload> impl = (entity_id, newName) =>
            throw new InvalidOperationException(
                $"{PreviewUpdateAssetName} delegate must not be invoked in synthetic tests; " +
                "scenarios (d)/(e) call IConfirmationTokenIssuer.IssueAsync directly.");
        return AIFunctionFactory.Create(
            impl,
            name: PreviewUpdateAssetName,
            description: "Synthetic WritePreview tool — descriptor only, delegate must not be dispatched.");
    }

    internal static AiToolDescriptor BuildPreviewUpdateAssetDescriptor(AIFunction fn) =>
        new(
            Scope,
            PreviewUpdateAssetName,
            _ => fn,
            AiToolKind.WritePreview,
            EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: ConfirmUpdateAssetName,
            PreviewPayloadType: typeof(SyntheticPreviewPayload));
}

/// <summary>
/// Structured payload returned by <c>synthetic_preview_update_asset</c> for
/// the issuer's canonicalize → hash → persist flow. Public surface is plain
/// POCO — no MemoryPack attributes (the issuer serializes via
/// <see cref="JsonSerializer"/>).
/// </summary>
internal sealed class SyntheticPreviewPayload
{
    public string EntityId { get; set; } = string.Empty;
    public string NewName { get; set; } = string.Empty;
}
