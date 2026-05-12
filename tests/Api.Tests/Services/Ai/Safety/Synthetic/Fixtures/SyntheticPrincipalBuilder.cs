using System.Security.Claims;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Fluent builder for <see cref="ClaimsPrincipal"/> instances scoped to AI
/// safety synthetic tests (PR-E / AB#660). Supports arbitrary combinations of
/// <c>oid</c>, <see cref="AiSafetyClaimTypes.EntityId"/>, and
/// <see cref="AiSafetyClaimTypes.HouseholdId"/> claims.
/// </summary>
/// <remarks>
/// <para>
/// Avoids hand-rolling <see cref="ClaimsIdentity"/> per test. Default
/// constructed identities authenticate via the literal authentication-type
/// <c>"Synthetic"</c>; the value is exposed so tests can pin assertions
/// against it if needed.
/// </para>
/// </remarks>
internal sealed class SyntheticPrincipalBuilder
{
    internal const string AuthenticationType = "Synthetic";
    internal const string ObjectIdClaim = "oid";

    private readonly List<Claim> _claims = [];

    internal SyntheticPrincipalBuilder WithObjectId(string oid)
    {
        _claims.Add(new Claim(ObjectIdClaim, oid));
        return this;
    }

    internal SyntheticPrincipalBuilder WithEntityClaim(string entityId)
    {
        _claims.Add(new Claim(AiSafetyClaimTypes.EntityId, entityId));
        return this;
    }

    internal SyntheticPrincipalBuilder WithHouseholdClaim(string householdId)
    {
        _claims.Add(new Claim(AiSafetyClaimTypes.HouseholdId, householdId));
        return this;
    }

    internal ClaimsPrincipal Build()
    {
        var identity = new ClaimsIdentity(_claims, AuthenticationType);
        return new ClaimsPrincipal(identity);
    }
}
