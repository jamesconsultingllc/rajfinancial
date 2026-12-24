namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Claim type constants used by AI safety invariants. Centralized to avoid magic
/// strings per AGENTS.md "No Magic Strings or Numbers" rule.
/// </summary>
/// <remarks>
/// These names are stable wire-protocol values asserted in JWTs by the auth
/// pipeline. Renaming requires a coordinated token-issuer update.
/// </remarks>
internal static class AiSafetyClaimTypes
{
    /// <summary>Single-entity scope. Caller is authorized for exactly one entity.</summary>
    internal const string EntityId = "entity_id";

    /// <summary>Household scope. Caller is authorized for any entity owned by the household.</summary>
    internal const string HouseholdId = "household_id";

    /// <summary>Tool argument key inspected when <see cref="EntityScopeRequirement.RequiresEntityClaim"/> is set.</summary>
    internal const string EntityIdArgument = "entity_id";

    /// <summary>
    /// Reserved tool-argument key for household-scoped invocations. Currently
    /// <see cref="EntityScopeRequirement.RequiresHouseholdClaim"/> enforcement only
    /// checks for the presence of a <see cref="HouseholdId"/> claim on the
    /// principal; per-argument household-id inspection (cross-checking the tool's
    /// argument against the claim) is deferred to a follow-up that lights up
    /// multi-household cross-checks. Centralized here so future enforcement
    /// doesn't introduce a magic string.
    /// </summary>
    internal const string HouseholdIdArgument = "household_id";
}
