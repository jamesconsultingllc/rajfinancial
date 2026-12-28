using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Middleware.RateLimit;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Tests.Middleware.RateLimit;

public sealed class RateLimitMiddlewareTests
{
    private static readonly RateLimitPolicy AiPolicy = new(
        RateLimitPolicyKind.AiToolCalling, 60, 1000, RateLimitFailureMode.FailClosed);

    private static (RateLimitMiddleware mw, Mock<IRateLimitPolicyResolver> resolver, Mock<IRateLimitStore> store)
        Build()
    {
        var resolver = new Mock<IRateLimitPolicyResolver>();
        var store = new Mock<IRateLimitStore>();
        var mw = new RateLimitMiddleware(resolver.Object, store.Object,
            NullLogger<RateLimitMiddleware>.Instance);
        return (mw, resolver, store);
    }

    private static TestFunctionContext Ctx(string functionName, string? userId)
    {
        var ctx = new TestFunctionContext { FunctionDefinitionValue = new TestFunctionDefinition(functionName) };
        if (userId is not null) ctx.Items[FunctionContextKeys.UserId] = userId;
        return ctx;
    }

    private static FunctionExecutionDelegate Next(Action<FunctionContext>? observe = null) =>
        ctx =>
        {
            observe?.Invoke(ctx);
            return Task.CompletedTask;
        };

    [Fact]
    public async Task Invoke_NoOpPolicy_PassesThrough()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(RateLimitResolution.None);
        var called = false;

        await mw.Invoke(Ctx("Foo", "u1"), Next(_ => called = true));

        called.Should().BeTrue();
        store.Verify(s => s.TryConsumeAsync(It.IsAny<string>(), It.IsAny<RateLimitPolicy>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Invoke_BypassPolicy_PassesThrough()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(RateLimitResolution.Bypass);

        await mw.Invoke(Ctx("Health", "u1"), Next());

        store.Verify(s => s.TryConsumeAsync(It.IsAny<string>(), It.IsAny<RateLimitPolicy>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Invoke_MissingUserId_PassesThroughWithoutCallingStore()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));

        await mw.Invoke(Ctx("AiFn", userId: null), Next());

        store.Verify(s => s.TryConsumeAsync(It.IsAny<string>(), It.IsAny<RateLimitPolicy>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public async Task Invoke_BlankUserId_BypassesRateLimitWithoutCallingStore(string userId)
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));

        await mw.Invoke(Ctx("AiFn", userId), Next());

        store.Verify(s => s.TryConsumeAsync(It.IsAny<string>(), It.IsAny<RateLimitPolicy>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Invoke_AllowedDecision_CallsNext()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RateLimitDecision.Allow());
        var called = false;

        await mw.Invoke(Ctx("AiFn", "user-42"), Next(_ => called = true));

        called.Should().BeTrue();
    }

    [Fact]
    public async Task Invoke_HashesUserIdBeforeCallingStore()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        string? capturedKey = null;
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .Callback<string, RateLimitPolicy, CancellationToken>((k, _, _) => capturedKey = k)
            .ReturnsAsync(RateLimitDecision.Allow());

        await mw.Invoke(Ctx("AiFn", "user-42"), Next());

        capturedKey.Should().NotBeNullOrEmpty();
        capturedKey.Should().NotBe("user-42", "raw user id must be hashed before persistence");
    }

    [Fact]
    public async Task Invoke_RejectedDecision_ThrowsRateLimitedException()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        var rejection = RateLimitDecision.RejectWindow(RateLimitWindow.Minute, TimeSpan.FromSeconds(45));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejection);

        var act = async () => await mw.Invoke(Ctx("AiFn", "u"), Next());

        var ex = await act.Should().ThrowAsync<RateLimitedException>();
        ex.Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(45));
        ex.Which.StoreUnavailable.Should().BeFalse();
        ex.Which.Window.Should().Be(RateLimitWindow.Minute);
    }

    [Fact]
    public async Task Invoke_FailClosedOnStoreException_ThrowsWithStoreUnavailable()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage offline"));

        var act = async () => await mw.Invoke(Ctx("AiFn", "u"), Next());

        var ex = await act.Should().ThrowAsync<RateLimitedException>();
        ex.Which.StoreUnavailable.Should().BeTrue();
    }

    [Fact]
    public async Task Invoke_FailOpenOnStoreException_PassesThrough()
    {
        var (mw, resolver, store) = Build();
        var failOpen = AiPolicy with { FailureMode = RateLimitFailureMode.FailOpen };
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(failOpen, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), failOpen, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage offline"));
        var called = false;

        await mw.Invoke(Ctx("AiFn", "u"), Next(_ => called = true));

        called.Should().BeTrue();
    }

    [Fact]
    public async Task Invoke_WhenInvocationCancelled_PropagatesTheCancellation()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var ctx = Ctx("AiFn", "u");
        ctx.SetCancellationToken(cts.Token);
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var act = async () => await mw.Invoke(ctx, Next());

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Invoke_FailClosedOnStoreTimeout_ThrowsWithStoreUnavailable()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        // A store client timeout: cancelled, but not the invocation.
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("The request was canceled due to the configured timeout."));

        var act = async () => await mw.Invoke(Ctx("AiFn", "u"), Next());

        var ex = await act.Should().ThrowAsync<RateLimitedException>(
            "a store timeout is a store outage and must fail closed (503), not surface as a cancellation");
        ex.Which.StoreUnavailable.Should().BeTrue();
    }

    [Fact]
    public async Task Invoke_FailOpenOnStoreTimeout_PassesThrough()
    {
        var (mw, resolver, store) = Build();
        var failOpen = AiPolicy with { FailureMode = RateLimitFailureMode.FailOpen };
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(failOpen, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), failOpen, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("The request was canceled due to the configured timeout."));
        var called = false;

        await mw.Invoke(Ctx("AiFn", "u"), Next(_ => called = true));

        called.Should().BeTrue();
    }

    [Fact]
    public async Task Invoke_FailOpenOnStoreException_TagsActivityWithStoreError()
    {
        var (mw, resolver, store) = Build();
        var failOpen = AiPolicy with { FailureMode = RateLimitFailureMode.FailOpen };
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(failOpen, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), failOpen, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage offline"));

        var outcome = await CaptureOutcomeTagAsync(() => mw.Invoke(Ctx("AiFn", "u"), Next()));

        outcome.Should().Be(RateLimitTelemetry.OutcomeStoreError,
            "fail-open store outage must be tagged store_error, not allowed");
    }

    [Fact]
    public async Task Invoke_FailClosedOnStoreException_TagsActivityWithStoreError()
    {
        var (mw, resolver, store) = Build();
        resolver.Setup(r => r.Resolve(It.IsAny<FunctionContext>())).Returns(new RateLimitResolution(AiPolicy, RajFinancial.Shared.Entities.Users.SubscriptionTier.Premium));
        store.Setup(s => s.TryConsumeAsync(It.IsAny<string>(), AiPolicy, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage offline"));

        var outcome = await CaptureOutcomeTagAsync(async () =>
        {
            try { await mw.Invoke(Ctx("AiFn", "u"), Next()); }
            catch (RateLimitedException) { /* expected */ }
        });

        outcome.Should().Be(RateLimitTelemetry.OutcomeStoreError,
            "fail-closed store outage must be tagged store_error, not rejected");
    }

    private static async Task<string?> CaptureOutcomeTagAsync(Func<Task> action)
    {
        using var parent = new System.Diagnostics.Activity(nameof(CaptureOutcomeTagAsync)).Start();
        string? outcome = null;
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = src => src.Name == RateLimitTelemetry.SourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                if (a.OperationName == RateLimitTelemetry.ActivityCheck && ReferenceEquals(a.Parent, parent))
                    outcome = a.GetTagItem(RateLimitTelemetry.OutcomeTag) as string;
            },
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        await action();
        return outcome;
    }

    private sealed class TestFunctionDefinition : FunctionDefinition
    {
        public TestFunctionDefinition(string name) => Name = name;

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
