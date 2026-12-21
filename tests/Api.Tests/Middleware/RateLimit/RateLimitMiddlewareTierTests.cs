using System.Collections.Immutable;
using System.Diagnostics;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Middleware.RateLimit;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Middleware.RateLimit;

/// <summary>
///     Verifies <see cref="RateLimitMiddleware" /> propagates the resolver's
///     <see cref="RateLimitResolution.Tier" /> onto the activity (and therefore
///     onto the emitted metrics via <see cref="RateLimitTelemetry" />), and that
///     the counter is shared across mid-window tier changes (documented behavior).
/// </summary>
public sealed class RateLimitMiddlewareTierTests
{
    /// <summary>
    /// Marks the async flow of the capture in progress. Tests run in parallel and activity
    /// listeners are global, so a listener samples and keeps only the activities of its own flow.
    /// </summary>
    private static readonly AsyncLocal<object?> CurrentCapture = new();

    private static readonly RateLimitPolicy FreePolicy = new(
        RateLimitPolicyKind.AiToolCalling, 20, 200, RateLimitFailureMode.FailClosed);

    private static readonly RateLimitPolicy PremiumPolicy = new(
        RateLimitPolicyKind.AiToolCalling, 60, 1000, RateLimitFailureMode.FailClosed);

    private static (RateLimitMiddleware mw, Mock<IRateLimitPolicyResolver> resolver, Mock<IRateLimitStore> store) Build()
    {
        var resolver = new Mock<IRateLimitPolicyResolver>();
        var store = new Mock<IRateLimitStore>();
        var mw = new RateLimitMiddleware(resolver.Object, store.Object,
            NullLogger<RateLimitMiddleware>.Instance);
        return (mw, resolver, store);
    }

    private static TestFunctionContext Ctx(string userId)
    {
        var ctx = new TestFunctionContext { FunctionDefinitionValue = new TierMwFunctionDefinition("AiFn") };
        ctx.Items[FunctionContextKeys.UserId] = userId;
        return ctx;
    }

    private static FunctionExecutionDelegate Next() => _ => Task.CompletedTask;

    [Fact]
    public async Task Allowed_request_tags_activity_with_free_tier()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(FreePolicy, SubscriptionTier.Free));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), FreePolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RateLimitDecision.Allow());

        var tag = await CaptureTierTagAsync(() => mw.Invoke(Ctx("u-free"), Next()));

        tag.Should().Be(RateLimitTelemetry.TierFree);
    }

    [Fact]
    public async Task Allowed_request_tags_activity_with_premium_tier()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(PremiumPolicy, SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), PremiumPolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RateLimitDecision.Allow());

        var tag = await CaptureTierTagAsync(() => mw.Invoke(Ctx("u-prem"), Next()));

        tag.Should().Be(RateLimitTelemetry.TierPremium);
    }

    [Fact]
    public async Task Rejected_request_tags_activity_with_caller_tier()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(FreePolicy, SubscriptionTier.Free));
        var rejection = RateLimitDecision.RejectWindow(RateLimitWindow.Minute, TimeSpan.FromSeconds(30));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), FreePolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejection);

        var tag = await CaptureTierTagAsync(async () =>
        {
            try { await mw.Invoke(Ctx("u-free"), Next()); }
            catch (RateLimitedException) { /* expected */ }
        });

        tag.Should().Be(RateLimitTelemetry.TierFree,
            "rejected counters must carry the caller's tier so dashboards can split rejects by tier");
    }

    [Fact]
    public async Task Counter_key_is_tier_agnostic_so_mid_window_tier_change_shares_count()
    {
        // Documents the chosen "tier-change mid-window" behavior: store keys
        // by (userIdHash, window) only — see RateLimitCounterEntity. A user
        // whose tier flips from Premium → Free mid-window does NOT spawn a
        // fresh counter; the middleware passes the same hashed user id both
        // times. The new tier's numeric limits apply to the existing count
        // on the next request.
        var (mw, resolver, store) = Build();
        var keys = new List<string>();
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), It.IsAny<RateLimitPolicy>(), It.IsAny<CancellationToken>()))
            .Callback<string, RateLimitPolicy, CancellationToken>((k, _, _) => keys.Add(k))
            .ReturnsAsync(RateLimitDecision.Allow());

        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(PremiumPolicy, SubscriptionTier.Premium));
        await mw.Invoke(Ctx("user-x"), Next());

        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(FreePolicy, SubscriptionTier.Free));
        await mw.Invoke(Ctx("user-x"), Next());

        keys.Should().HaveCount(2);
        keys[0].Should().Be(keys[1], "same user id must produce the same counter key regardless of tier change");
    }

    [Fact]
    public async Task Free_caller_rejected_when_store_says_over_free_quota_while_Premium_permitted()
    {
        // Behavior assertion (not just tag): with the resolver returning the per-tier
        // policy, the store enforces the *tier's* numeric limits. Simulate a counter
        // that's already past the Free 20rpm boundary but still under Premium 60rpm —
        // the Free caller must be rejected, the Premium caller must pass.
        var (mw, resolver, store) = Build();

        // Free caller — store rejects (over the 20rpm Free policy).
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(FreePolicy, SubscriptionTier.Free));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), FreePolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RateLimitDecision.RejectWindow(RateLimitWindow.Minute, TimeSpan.FromSeconds(30)));

        var freeAct = async () => await mw.Invoke(Ctx("u-free"), Next());
        await freeAct.Should().ThrowAsync<RateLimitedException>(
            "Free caller past the Free 20rpm boundary must be rejected with 429");

        // Premium caller — store allows (under the 60rpm Premium policy) at the same call count.
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>()))
            .Returns(new RateLimitResolution(PremiumPolicy, SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), PremiumPolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RateLimitDecision.Allow());

        var called = false;
        await mw.Invoke(Ctx("u-prem"), _ => { called = true; return Task.CompletedTask; });
        called.Should().BeTrue("Premium caller at the same usage level must be permitted (60rpm limit)");
    }

    private static async Task<string?> CaptureTierTagAsync(Func<Task> action)
    {
        using var parent = new Activity(nameof(CaptureTierTagAsync)).Start();
        var marker = new object();
        CurrentCapture.Value = marker;
        string? captured = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = src => src.Name == RateLimitTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ReferenceEquals(CurrentCapture.Value, marker) ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = a =>
            {
                if (!ReferenceEquals(CurrentCapture.Value, marker)
                    || a.OperationName != RateLimitTelemetry.ActivityCheck
                    || !ReferenceEquals(a.Parent, parent)) return;
                captured = a.GetTagItem(RateLimitTelemetry.SubscriptionTierTag) as string;
            },
        };
        ActivitySource.AddActivityListener(listener);
        await action();
        return captured;
    }

    private sealed class TierMwFunctionDefinition : FunctionDefinition
    {
        public TierMwFunctionDefinition(string name) => Name = name;
        public override string PathToAssembly => string.Empty;
        public override string EntryPoint => string.Empty;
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
