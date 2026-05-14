using System.Reflection;
using NetArchTest.Rules;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// Rate-limit architectural invariants.
// ----------------------------------------------------------------------------
// 1. IRateLimitStore implementations live under
//    `RajFinancial.Api.Services.RateLimit.Storage` and are sealed (leaf types).
// 2. The rate-limit middleware depends only on the IRateLimitStore abstraction,
//    not on any concrete implementation — keeps the storage decision swappable.
// Enforced: plan docs/plans (B1 PR-1) + AGENTS.md general "interfaces over
// concretions" + "sealed leaves" patterns.
// ============================================================================
public class RateLimitInvariantsTests
{
    private static readonly System.Reflection.Assembly ApiAssembly =
        typeof(IRateLimitStore).Assembly;

    private const string StorageNamespace = "RajFinancial.Api.Services.RateLimit.Storage";

    [Fact]
    public void RateLimitStoreImplementations_ShouldLiveUnderStorageNamespace()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ImplementInterface(typeof(IRateLimitStore))
            .And()
            .AreClasses()
            .Should()
            .ResideInNamespaceStartingWith(StorageNamespace)
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "IRateLimitStore implementations must live under "
            + StorageNamespace
            + " (or a sub-namespace) so the storage abstraction is swappable. Offenders: "
            + string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void RateLimitStoreImplementations_ShouldBeSealed()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ImplementInterface(typeof(IRateLimitStore))
            .And()
            .AreClasses()
            .Should()
            .BeSealed()
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "IRateLimitStore implementations must be sealed (leaf types). Offenders: "
            + string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void RateLimitMiddleware_ShouldNotDependOnConcreteStore()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ResideInNamespace("RajFinancial.Api.Middleware.RateLimit")
            .Should()
            .NotHaveDependencyOn("RajFinancial.Api.Services.RateLimit.Storage.TableStorageRateLimitStore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "Rate-limit middleware must depend on IRateLimitStore, not on the "
            + "concrete TableStorageRateLimitStore. Offenders: "
            + string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void RateLimitTelemetry_SubscriptionTierTag_HasClosedTaxonomy()
    {
        // Every SubscriptionTier enum value must have a matching tag-value
        // constant declared on RateLimitTelemetry, and an Unknown sentinel
        // must exist for defensive `(SubscriptionTier)int` casts. Anyone
        // adding a new tier MUST add the corresponding telemetry constant
        // and extend RateLimitTelemetry.TierTagValue — this test fails the
        // build otherwise so the closed taxonomy can't silently drift.
        var telemetry = typeof(RateLimitTelemetry);
        var constants = telemetry
            .GetFields(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public)
            .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
            .Where(f => f.Name.StartsWith("Tier", StringComparison.Ordinal))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

        constants.Should().ContainKey("TierUnknown",
            "an Unknown sentinel is required so out-of-range enum casts degrade to a known tag value");

        // Exact-set assertion: the declared tag values MUST be {"free","premium","unknown"}
        // — no more, no less. Catches typos ("free2", "Premium ") that mapper-consistency
        // alone would not detect, and guards against undocumented tag values creeping in.
        var expectedValues = new HashSet<string>(StringComparer.Ordinal) { "free", "premium", "unknown" };
        var actualValues = constants.Values.ToHashSet(StringComparer.Ordinal);
        actualValues.Should().BeEquivalentTo(expectedValues,
            "subscription.tier telemetry tag must use the documented closed taxonomy verbatim — extending it requires updating the metric schema docs and dashboards");

        foreach (var tier in Enum.GetValues<SubscriptionTier>())
        {
            var expectedConstantName = $"Tier{tier}";
            constants.Should().ContainKey(expectedConstantName,
                $"SubscriptionTier.{tier} must have a matching RateLimitTelemetry.{expectedConstantName} constant");

            var actualTag = RateLimitTelemetry.TierTagValue(tier);
            actualTag.Should().Be(constants[expectedConstantName],
                $"RateLimitTelemetry.TierTagValue({tier}) must return the {expectedConstantName} constant");
        }

        // The Unknown sentinel must also be returned for unmapped casts —
        // confirms the closed taxonomy is enforced at runtime.
        RateLimitTelemetry.TierTagValue((SubscriptionTier)99).Should().Be(constants["TierUnknown"]);
    }
}
