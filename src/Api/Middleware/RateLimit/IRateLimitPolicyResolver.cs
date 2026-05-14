using Microsoft.Azure.Functions.Worker;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Middleware.RateLimit;

/// <summary>Resolves the <see cref="RateLimitPolicy" /> for a function invocation.</summary>
public interface IRateLimitPolicyResolver
{
    /// <summary>
    ///     Resolves the policy for the function defined in <paramref name="context" />.
    ///     Returns <see cref="RateLimitResolution.None" /> for functions without a
    ///     <see cref="RateLimitPolicyAttribute" />. The returned
    ///     <see cref="RateLimitResolution.Tier" /> reflects the
    ///     <see cref="RajFinancial.Shared.Entities.Users.SubscriptionTier" /> the policy
    ///     was selected for and is suitable for use as a telemetry tag.
    /// </summary>
    RateLimitResolution Resolve(FunctionContext context);
}
