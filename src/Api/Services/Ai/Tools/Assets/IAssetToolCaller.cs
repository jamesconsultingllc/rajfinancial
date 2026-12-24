using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

/// <summary>
/// The only source of the owner for the asset tools. When the caller-owned rule publishes the
/// verified caller's object id as a typed value, only <see cref="RequestContextAssetToolCaller"/>
/// changes, to read that value.
/// </summary>
internal interface IAssetToolCaller
{
    /// <summary>The verified caller's object id. Throws when there is no such caller.</summary>
    Guid GetCallerId(AIFunctionArguments arguments);
}

/// <summary>Reads the caller from the request context, with the caller-owned rule's own check.</summary>
internal sealed class RequestContextAssetToolCaller : IAssetToolCaller
{
    public Guid GetCallerId(AIFunctionArguments arguments)
    {
        var context = AiSafetyArgumentReader.ResolveRequestContext(arguments, "assets", AiToolScopes.Assets);
        if (CallerObjectIdVerifier.Verify(context.Principal, context.CallerSubjectHash) is not null)
        {
            throw new InvalidOperationException("The asset tools need a signed-in caller.");
        }

        // Verified: every non-empty object id claim holds the same valid id.
        var claims = context.Principal.FindAll(JwtClaimNames.ObjectIdLongForm)
            .Concat(context.Principal.FindAll(JwtClaimNames.Oid));
        return Guid.Parse(claims.First(claim => !string.IsNullOrWhiteSpace(claim.Value)).Value);
    }
}
