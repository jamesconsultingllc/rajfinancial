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
/// ambiguous and rejected. Claims on identities that are not authenticated are
/// ignored. The value must be a GUID in the hyphenated form that Entra issues,
/// so one caller cannot appear under two hashes, and hashing it with
/// <see cref="CallerSubjectHasher"/> must give the request's caller hash, so the
/// identity that a confirmation token is bound to is the identity the tool acts
/// for.
/// </para>
/// </remarks>
internal static class CallerObjectIdVerifier
{
    private const string HYPHENATED_FORMAT = "D";

    /// <summary>
    /// Returns <c>null</c> and sets <paramref name="caller"/> when the caller
    /// passes every check, otherwise one of the fixed
    /// <c>AiSafetyTelemetry.ErrorTypeCaller*</c> reason codes.
    /// </summary>
    internal static string? Verify(ClaimsPrincipal? principal, string? callerSubjectHash, out VerifiedCaller? caller)
    {
        caller = null;
        if (principal?.Identity is not { IsAuthenticated: true })
        {
            return AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated;
        }

        var objectId = ReadSingleObjectId(principal);
        if (objectId is null || !TryParseHyphenated(objectId, out var parsed) || parsed == Guid.Empty)
        {
            return AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid;
        }

        if (string.IsNullOrWhiteSpace(callerSubjectHash)
            || !string.Equals(CallerSubjectHasher.Hash(objectId), callerSubjectHash, StringComparison.Ordinal))
        {
            return AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch;
        }

        caller = new VerifiedCaller(parsed);
        return null;
    }

    // TryParseExact also accepts surrounding white space, so compare the result with the input.
    private static bool TryParseHyphenated(string value, out Guid parsed) =>
        Guid.TryParseExact(value, HYPHENATED_FORMAT, out parsed)
        && string.Equals(parsed.ToString(HYPHENATED_FORMAT), value, StringComparison.OrdinalIgnoreCase);

    private static string? ReadSingleObjectId(ClaimsPrincipal principal)
    {
        var values = principal.Identities
            .Where(i => i.IsAuthenticated)
            .SelectMany(i => i.FindAll(JwtClaimNames.ObjectIdLongForm).Concat(i.FindAll(JwtClaimNames.Oid)))
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.Ordinal)
            .Take(2)
            .ToList();

        return values.Count == 1 ? values[0] : null;
    }
}
