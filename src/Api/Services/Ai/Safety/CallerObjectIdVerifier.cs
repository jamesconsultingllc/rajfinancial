using System.Security.Claims;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Pure predicate backing <see cref="EntityScopeRequirement.CallerOwned"/>: is
/// the principal an authenticated caller with exactly one valid object id
/// that matches the request's caller hash?
/// </summary>
/// <remarks>
/// <para>
/// Shared by <c>SafetyAIFunction</c> (invocation time) and
/// <c>AiConfirmFunction</c> (confirm time) so both sites apply identical rules.
/// </para>
/// <para>
/// The object id is read from the long-form and short <c>oid</c> claims, as
/// <c>AiRequestContextMiddleware</c> does. Every non-empty value across both
/// claim types must be the same string; more than one distinct value is
/// ambiguous and rejected. The value must parse as a GUID, and hashing it with
/// <see cref="CallerSubjectHasher"/> must give the request's caller hash, so the
/// identity that a confirmation token is bound to is the identity the tool acts
/// for.
/// </para>
/// </remarks>
internal static class CallerObjectIdVerifier
{
    /// <summary>
    /// Returns <c>null</c> when the caller passes every check, otherwise one of
    /// the fixed <c>AiSafetyTelemetry.ErrorTypeCaller*</c> reason codes.
    /// </summary>
    internal static string? Verify(ClaimsPrincipal? principal, string? callerSubjectHash)
    {
        if (principal?.Identity is not { IsAuthenticated: true })
        {
            return AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated;
        }

        var objectId = ReadSingleObjectId(principal);
        if (objectId is null || !Guid.TryParse(objectId, out var parsed) || parsed == Guid.Empty)
        {
            return AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid;
        }

        if (string.IsNullOrWhiteSpace(callerSubjectHash)
            || !string.Equals(CallerSubjectHasher.Hash(objectId), callerSubjectHash, StringComparison.Ordinal))
        {
            return AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch;
        }

        return null;
    }

    /// <summary>
    /// The caller's object id, only when the caller passes <see cref="Verify"/>.
    /// </summary>
    internal static bool TryGetCallerId(ClaimsPrincipal? principal, string? callerSubjectHash, out Guid callerId)
    {
        callerId = Guid.Empty;
        return Verify(principal, callerSubjectHash) is null
            && Guid.TryParse(ReadSingleObjectId(principal!), out callerId);
    }

    private static string? ReadSingleObjectId(ClaimsPrincipal principal)
    {
        var values = principal.FindAll(JwtClaimNames.ObjectIdLongForm)
            .Concat(principal.FindAll(JwtClaimNames.Oid))
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.Ordinal)
            .Take(2)
            .ToList();

        return values.Count == 1 ? values[0] : null;
    }
}
