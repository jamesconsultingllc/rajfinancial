// ============================================================================
// RAJ Financial - Subscription Tier
// ============================================================================
// Distinct from the authorization tier (Owner/Grant/Admin) — this represents
// a billing/feature tier on the UserProfile, driving per-tier AI rate limits.
// ============================================================================

namespace RajFinancial.Shared.Entities.Users;

/// <summary>
///     The user's subscription/billing tier, used to select per-tier quotas
///     (e.g. AI tool-calling rate limits).
/// </summary>
/// <remarks>
///     Distinct from <c>authz.tier</c> (Owner/Grant/Admin). Default for newly
///     provisioned and backfilled users is <see cref="Premium" /> to preserve
///     existing behavior; downgrade to <see cref="Free" /> is an explicit
///     opt-down via future admin/billing tooling.
/// </remarks>
public enum SubscriptionTier
{
    Free = 0,
    Premium = 1
}
