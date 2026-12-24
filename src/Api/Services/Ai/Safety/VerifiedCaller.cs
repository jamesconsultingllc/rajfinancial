using System.Security.Claims;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// The signed-in caller of an <see cref="EntityScopeRequirement.CallerOwned"/>
/// tool call, after <see cref="Verify"/> accepted it. A
/// caller-owned tool takes the owner of the records it works on from
/// <see cref="ObjectId"/> and from nowhere else.
/// </summary>
/// <remarks>
/// <para>
/// <c>SafetyAIFunction</c> and <c>AiConfirmFunction</c> publish it on
/// <see cref="AIFunctionArguments.Context"/> for the one call they verified. The
/// model cannot write to that dictionary. A tool built with
/// <see cref="CallerOwnedTool"/> receives it as a delegate parameter.
/// </para>
/// <para>
/// The per-call dictionary is used instead of <c>IAiRequestContextAccessor</c> so
/// the value exists only when the caller-owned check ran for this call. A tool
/// registered under another scope finds nothing and fails.
/// </para>
/// <para>
/// The constructor is private, so <see cref="Verify"/> is the only way to get an
/// instance.
/// </para>
/// </remarks>
internal sealed class VerifiedCaller
{
    private const string HYPHENATED_FORMAT = "D";

    // Private key object: other code cannot look the entry up by name or replace it by
    // accident. It is not a barrier to code that enumerates or clears the dictionary.
    private static readonly object ContextKey = new();

    private VerifiedCaller(Guid objectId) => ObjectId = objectId;

    /// <summary>The caller's Entra object id.</summary>
    public Guid ObjectId { get; }

    /// <summary>
    /// Is the principal an authenticated caller with exactly one valid object id
    /// that matches the request's caller hash? Returns <c>null</c> and sets
    /// <paramref name="caller"/> when it is, otherwise one of the fixed
    /// <c>AiSafetyTelemetry.ErrorTypeCaller*</c> reason codes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Used at invocation time and again at confirm time, so both apply the same rules.
    /// </para>
    /// <para>
    /// The object id is read from the long-form and short <c>oid</c> claims, as
    /// <c>AiRequestContextMiddleware</c> does, but only on authenticated identities.
    /// Every non-empty value must be the same string; more than one distinct value
    /// is ambiguous and rejected. The value must be a GUID in the lower-case
    /// hyphenated form that Entra issues. The middleware and the other scopes hash
    /// the claim as it was received, so another spelling of the same GUID would
    /// give the caller a second hash. Hashing it with
    /// <see cref="CallerSubjectHasher"/> must give the request's caller hash, so the
    /// identity that a confirmation token is bound to is the identity the tool acts for.
    /// </para>
    /// </remarks>
    internal static string? Verify(ClaimsPrincipal? principal, string? callerSubjectHash, out VerifiedCaller? caller)
    {
        caller = null;
        if (principal?.Identity is not { IsAuthenticated: true })
        {
            return AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated;
        }

        var objectId = ReadSingleObjectId(principal);
        if (objectId is null || !TryParseCanonical(objectId, out var parsed) || parsed == Guid.Empty)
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

    /// <summary>Makes this caller available to the tool invoked with <paramref name="arguments"/>.</summary>
    internal void PublishTo(AIFunctionArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        arguments.Context ??= new Dictionary<object, object?>();
        arguments.Context[ContextKey] = this;
    }

    /// <summary>
    /// Returns the verified caller for this call. Throws
    /// <see cref="InvalidOperationException"/> when none was published.
    /// </summary>
    internal static VerifiedCaller Require(AIFunctionArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Context is { } context
            && context.TryGetValue(ContextKey, out var value)
            && value is VerifiedCaller caller)
        {
            return caller;
        }

        throw new InvalidOperationException(
            "No verified caller was published for this tool call. Register the tool with the " +
            "caller-owned entity scope and invoke it through the AI tool registry.");
    }

    // TryParseExact also accepts upper case and surrounding white space, so compare with the input.
    private static bool TryParseCanonical(string value, out Guid parsed) =>
        Guid.TryParseExact(value, HYPHENATED_FORMAT, out parsed)
        && string.Equals(parsed.ToString(HYPHENATED_FORMAT), value, StringComparison.Ordinal);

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
