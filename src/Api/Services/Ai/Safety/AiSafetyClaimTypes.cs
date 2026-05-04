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

    /// <summary>Tool argument key inspected when <see cref="EntityScopeRequirement.RequiresHouseholdClaim"/> is set.</summary>
    internal const string HouseholdIdArgument = "household_id";
}
