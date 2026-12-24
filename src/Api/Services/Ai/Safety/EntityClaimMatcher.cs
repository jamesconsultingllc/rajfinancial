using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Pure predicate: does the supplied <see cref="ClaimsPrincipal"/> carry a
/// matching <see cref="AiSafetyClaimTypes.EntityId"/> claim for the requested
/// entity id?
/// </summary>
/// <remarks>
/// Extracted from <c>SafetyAIFunction.EnforceEntityClaim</c> so the same
/// match semantics back two call sites — preview-time scope enforcement in
/// <c>SafetyAIFunction</c> and confirm-time re-check in
/// <c>AiConfirmFunction</c>. A future change to how entity claims are
/// matched (e.g. case-insensitive, normalized) propagates to both sites
/// from one location.
/// </remarks>
internal static class EntityClaimMatcher
{
    /// <summary>
    /// Returns <c>true</c> when <paramref name="principal"/> carries at least
    /// one <see cref="AiSafetyClaimTypes.EntityId"/> claim whose value is an
    /// exact ordinal match for <paramref name="entityId"/>. Returns
    /// <c>false</c> when the principal carries no such claim or when
    /// <paramref name="entityId"/> is null/whitespace.
    /// </summary>
    /// <remarks>
    /// Ordinal string comparison intentionally matches the semantics already
    /// in production at <c>SafetyAIFunction.EnforceEntityClaim</c>; entity ids
    /// are stable opaque identifiers, never user-typed names, so
    /// case-insensitive matching would only mask data-quality bugs.
    /// </remarks>
    internal static bool PrincipalHasMatchingEntityClaim(ClaimsPrincipal principal, string? entityId)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (string.IsNullOrWhiteSpace(entityId))
        {
            return false;
        }

        return principal
            .FindAll(AiSafetyClaimTypes.EntityId)
            .Any(c => string.Equals(c.Value, entityId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="principal"/> carries at least
    /// one non-empty <see cref="AiSafetyClaimTypes.HouseholdId"/> claim. Used
    /// by both <c>SafetyAIFunction</c> (preview-time, see
    /// <c>EnforceHouseholdClaim</c>) and <c>AiConfirmFunction</c> (confirm-time
    /// re-check) so a household revoked between preview and confirm blocks
    /// the cached write.
    /// </summary>
    internal static bool PrincipalHasHouseholdClaim(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal
            .FindAll(AiSafetyClaimTypes.HouseholdId)
            .Any(c => !string.IsNullOrWhiteSpace(c.Value));
    }

    /// <summary>
    /// <see cref="EntityScopeRequirement.CallerOwned"/> invocation check shared
    /// by <c>SafetyAIFunction</c> and <c>AiConfirmFunction</c>: the caller must
    /// pass <see cref="CallerObjectIdVerifier.Verify"/>, no argument may name
    /// another target (<see cref="CallerOwnedArgumentInspector.InspectArguments"/>),
    /// and the arguments must match the tool's schema
    /// (<see cref="CallerOwnedArgumentMatcher.Match"/>). When allowed, publishes the
    /// <see cref="VerifiedCaller"/> for the tool and returns <c>null</c>; otherwise
    /// returns a fixed reason code.
    /// </summary>
    internal static string? CallerOwnedInvocationViolation(
        ClaimsPrincipal? principal,
        string? callerSubjectHash,
        AIFunctionArguments arguments,
        JsonElement schema)
    {
        var reason = CallerObjectIdVerifier.Verify(principal, callerSubjectHash, out var caller)
            ?? CallerOwnedArgumentInspector.InspectArguments(arguments)
            ?? CallerOwnedArgumentMatcher.Match(arguments, schema);
        if (reason is null)
        {
            caller!.PublishTo(arguments);
        }

        return reason;
    }

    /// <summary>
    /// <see cref="EntityScopeRequirement.CallerOwned"/> confirm-time check: the
    /// confirming caller must still pass <see cref="CallerObjectIdVerifier.Verify"/>,
    /// the token must have been issued to the same caller hash, and no entity
    /// may be bound to it. Returns <c>null</c> when allowed, otherwise a fixed
    /// reason code.
    /// </summary>
    internal static string? CallerOwnedTokenViolation(
        ClaimsPrincipal? principal,
        string? callerSubjectHash,
        string? tokenCallerSubjectHash,
        string? boundEntityId)
    {
        var reason = CallerObjectIdVerifier.Verify(principal, callerSubjectHash, out _);
        if (reason is not null)
        {
            return reason;
        }

        if (!string.Equals(tokenCallerSubjectHash, callerSubjectHash, StringComparison.Ordinal))
        {
            return AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch;
        }

        return string.IsNullOrEmpty(boundEntityId) ? null : AiSafetyTelemetry.ErrorTypeCallerOwnedEntityBound;
    }
}
