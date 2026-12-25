namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Declares the entity-scope contract that every invocation of a tool must
/// satisfy. Enforced per-call by <c>SafetyAIFunction</c> against the caller's
/// authenticated <see cref="System.Security.Claims.ClaimsPrincipal"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Unknown"/> is the explicit non-default zero value to avoid the
/// "forgot to set, defaulted to None, lost AC3" failure mode flagged by
/// reviewers. Registry validation rejects any descriptor with
/// <see cref="Unknown"/>. Production hosts additionally reject
/// <see cref="None"/> outside <c>AiToolKind.Diagnostic</c> tools.
/// </para>
/// </remarks>
internal enum EntityScopeRequirement
{
    /// <summary>
    /// Default value. Reserved sentinel — registry rejects descriptors whose
    /// EntityScope is <see cref="Unknown"/>.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// No entity claim required. Restricted exclusively to
    /// <c>AiToolKind.Diagnostic</c> tools (e.g., ping, capability probes); the
    /// registry rejects <see cref="None"/> on any other tool kind, including
    /// <c>Read</c>. Forbidden on <c>WritePreview</c>/<c>Confirm</c> in production.
    /// </summary>
    None = 1,

    /// <summary>
    /// Caller must present an entity claim that matches the entity referenced
    /// in the tool arguments. Cross-entity invocations are rejected.
    /// </summary>
    RequiresEntityClaim = 2,

    /// <summary>
    /// Caller must present a household claim that covers every entity touched
    /// by the tool. Permits aggregation across multiple owned entities.
    /// </summary>
    RequiresHouseholdClaim = 3,

    /// <summary>
    /// The tool only ever acts on records owned by the signed-in caller. The
    /// caller must be authenticated with exactly one valid object id that
    /// matches the request's caller hash. The tool takes the owner from
    /// <see cref="VerifiedCaller"/> only, never from the model. Build it with
    /// <see cref="CallerOwnedTool"/>. As defense in depth, arguments that are named
    /// like an owner, are not declared, or cannot be checked are rejected.
    /// </summary>
    CallerOwned = 4,
}
