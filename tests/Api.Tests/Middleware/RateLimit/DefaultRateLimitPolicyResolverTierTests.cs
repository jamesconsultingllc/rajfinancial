using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.RateLimit;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Middleware.RateLimit;

/// <summary>
///     Tier-aware behavior of <see cref="DefaultRateLimitPolicyResolver" />.
///     Verifies the §4.4–4.5 contract: per-tier policy selection, most-permissive
///     fallback for missing/unknown tier, and that <c>kindCache</c> stays
///     tier-agnostic (does not bake a caller's tier into the per-entry-point
///     cache).
/// </summary>
public sealed class DefaultRateLimitPolicyResolverTierTests
{
    [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)]
    private static class AiAttributedTarget
    {
        public static void Endpoint()
        {
            // Intentionally empty — exists only so reflection can find a real
            // MethodInfo carrying the RateLimitPolicy attribute.
        }
    }

    private static (DefaultRateLimitPolicyResolver resolver, RateLimitOptions options) Build(
        int freeRpm = 20, int freeRph = 200, int premiumRpm = 60, int premiumRph = 1000)
    {
        var options = new RateLimitOptions
        {
            Enabled = true,
            StorageConnectionName = "AzureWebJobsStorage",
            TableName = "RateLimitCounters",
            AiTierPolicies = new Dictionary<SubscriptionTier, AiPolicyOptions>
            {
                [SubscriptionTier.Free] = new()
                {
                    RequestsPerMinute = freeRpm,
                    RequestsPerHour = freeRph,
                    FailureMode = RateLimitFailureMode.FailClosed,
                },
                [SubscriptionTier.Premium] = new()
                {
                    RequestsPerMinute = premiumRpm,
                    RequestsPerHour = premiumRph,
                    FailureMode = RateLimitFailureMode.FailClosed,
                },
            },
        };
        var monitor = new StaticOptionsMonitor(options);
        return (new DefaultRateLimitPolicyResolver(monitor), options);
    }

    private static TestFunctionContext AiContext(SubscriptionTier? tier, object? tierOverride = null)
    {
        var ep = $"{typeof(AiAttributedTarget).FullName}.{nameof(AiAttributedTarget.Endpoint)}";
        var ctx = new TestFunctionContext
        {
            FunctionDefinitionValue = new TierResolverFunctionDefinition(name: "AiFn", entryPoint: ep),
        };
        if (tierOverride is not null)
            ctx.Items[FunctionContextKeys.SubscriptionTier] = tierOverride;
        else if (tier is { } t)
            ctx.Items[FunctionContextKeys.SubscriptionTier] = t;
        return ctx;
    }

    [Fact]
    public void Free_caller_gets_free_policy_limits()
    {
        var (resolver, _) = Build();

        var resolution = resolver.Resolve(AiContext(SubscriptionTier.Free));

        resolution.Tier.Should().Be(SubscriptionTier.Free);
        resolution.Policy.Kind.Should().Be(RateLimitPolicyKind.AiToolCalling);
        resolution.Policy.RequestsPerMinute.Should().Be(20);
        resolution.Policy.RequestsPerHour.Should().Be(200);
    }

    [Fact]
    public void Premium_caller_gets_premium_policy_limits()
    {
        var (resolver, _) = Build();

        var resolution = resolver.Resolve(AiContext(SubscriptionTier.Premium));

        resolution.Tier.Should().Be(SubscriptionTier.Premium);
        resolution.Policy.RequestsPerMinute.Should().Be(60);
        resolution.Policy.RequestsPerHour.Should().Be(1000);
    }

    [Fact]
    public void Missing_tier_in_items_falls_back_to_premium_most_permissive()
    {
        var (resolver, _) = Build();

        var resolution = resolver.Resolve(AiContext(tier: null));

        resolution.Tier.Should().Be(SubscriptionTier.Premium,
            "missing SubscriptionTier in context.Items must degrade to Premium (most-permissive), never silently downgrade");
        resolution.Policy.RequestsPerMinute.Should().Be(60);
    }

    [Fact]
    public void Non_subscriptiontier_items_value_falls_back_to_premium()
    {
        var (resolver, _) = Build();

        // Wrong runtime type stashed under the SubscriptionTier key — must not crash,
        // must fall back to Premium.
        var resolution = resolver.Resolve(AiContext(tier: null, tierOverride: "Free"));

        resolution.Tier.Should().Be(SubscriptionTier.Premium);
        resolution.Policy.RequestsPerMinute.Should().Be(60);
    }

    [Fact]
    public void Undefined_enum_cast_in_items_falls_back_to_premium()
    {
        var (resolver, _) = Build();

        // An out-of-range int cast to SubscriptionTier ((SubscriptionTier)99) satisfies
        // `is SubscriptionTier` by type, but Enum.IsDefined must reject it so an attacker
        // (or careless caller) cannot smuggle in a tier that bypasses the closed taxonomy.
        var resolution = resolver.Resolve(AiContext(tier: null, tierOverride: (SubscriptionTier)99));

        resolution.Tier.Should().Be(SubscriptionTier.Premium,
            "undefined enum casts must degrade to Premium (most-permissive fallback) not silently apply unknown limits");
        resolution.Policy.RequestsPerMinute.Should().Be(60);
    }

    [Fact]
    public void KindCache_is_tier_agnostic_across_callers()
    {
        // Hit the same entry-point with two different tiers back-to-back.
        // Both must resolve to the correct per-tier policy — proving the
        // entry-point→Kind cache does not freeze a tier on first call.
        var (resolver, _) = Build();

        var premium = resolver.Resolve(AiContext(SubscriptionTier.Premium));
        var free = resolver.Resolve(AiContext(SubscriptionTier.Free));

        premium.Tier.Should().Be(SubscriptionTier.Premium);
        premium.Policy.RequestsPerMinute.Should().Be(60);
        free.Tier.Should().Be(SubscriptionTier.Free);
        free.Policy.RequestsPerMinute.Should().Be(20);
    }

    private sealed class StaticOptionsMonitor(RateLimitOptions value) : IOptionsMonitor<RateLimitOptions>
    {
        public RateLimitOptions CurrentValue { get; } = value;
        public RateLimitOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<RateLimitOptions, string?> listener) => null;
    }

    private sealed class TierResolverFunctionDefinition : FunctionDefinition
    {
        public TierResolverFunctionDefinition(string name, string entryPoint)
        {
            Name = name;
            EntryPoint = entryPoint;
            PathToAssembly = typeof(AiAttributedTarget).Assembly.Location;
        }

        public override string PathToAssembly { get; }
        public override string EntryPoint { get; }
        public override string Id => Name;
        public override string Name { get; }
        public override IImmutableDictionary<string, BindingMetadata> InputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override IImmutableDictionary<string, BindingMetadata> OutputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override ImmutableArray<FunctionParameter> Parameters { get; } =
            ImmutableArray<FunctionParameter>.Empty;
    }
}
