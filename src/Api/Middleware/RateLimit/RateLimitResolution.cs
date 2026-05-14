using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Middleware.RateLimit;

/// <summary>
///     Result of resolving the rate-limit policy for a function invocation,
///     including the <see cref="SubscriptionTier" /> the policy was selected for
///     so callers (e.g. middleware) can attach the tier to telemetry without
///     re-reading <see cref="Microsoft.Azure.Functions.Worker.FunctionContext.Items" />.
/// </summary>
public readonly record struct RateLimitResolution(RateLimitPolicy Policy, SubscriptionTier Tier)
{
    /// <summary>
    ///     Sentinel for functions with no enforcement. The <see cref="Tier" /> is irrelevant
    ///     in this case and defaults to <see cref="SubscriptionTier.Premium" /> so any
    ///     telemetry that does inspect it sees the most-permissive value.
    /// </summary>
    public static RateLimitResolution None { get; } = new(RateLimitPolicy.None, SubscriptionTier.Premium);

    /// <summary>Sentinel for explicit-bypass endpoints (e.g., health probes).</summary>
    public static RateLimitResolution Bypass { get; } = new(RateLimitPolicy.Bypass, SubscriptionTier.Premium);
}
