using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Ai;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Tests.Middleware.Ai;

// Round-14 regression guard: when TryBuildSnapshot returns null (anonymous /
// non-AI / claims-missing invocation), the middleware MUST still publish a
// null snapshot onto the accessor so this invocation does not see the
// previous request's stale context. The accessor is backed by AsyncLocal<T>
// on a singleton, and a continuation from an earlier authenticated AI
// request can leave its context attached to the current ExecutionContext —
// without an explicit overwrite, the no-snapshot path would leak.
public class AiRequestContextMiddlewareLeakGuardTests
{
    [Fact]
    public async Task Invocation_without_snapshot_does_not_leak_previous_current()
    {
        var accessor = new AiRequestContextAccessor();
        var middleware = new AiRequestContextMiddleware();

        // Simulate a previous request that set Current on this ExecutionContext
        // (the common real-world cause: an earlier authenticated AI invocation
        // whose continuation left its AsyncLocal value attached).
        var previousContext = new AiRequestContext(
            new ClaimsPrincipal(new ClaimsIdentity()),
            CallerSubjectHash: "stale-hash-deadbeef",
            RequestActivity: null,
            RequestScope: new ServiceCollection().BuildServiceProvider());
        accessor.Current = previousContext;

        // New invocation with no claims principal — TryBuildSnapshot returns null.
        var ctx = BuildContextWithoutPrincipal(accessor);

        string? observedHash = "not-yet-set";
        bool observedAccessorWasNull = false;
        await middleware.Invoke(ctx, _ =>
        {
            observedAccessorWasNull = accessor.Current is null;
            observedHash = accessor.Current?.CallerSubjectHash;
            return Task.CompletedTask;
        });

        observedAccessorWasNull.Should().BeTrue(
            "an invocation without a snapshot must observe a null accessor, not the previous request's context");
        observedHash.Should().BeNull();

        // We deliberately do NOT assert accessor.Current after the await:
        // AsyncLocal mutations made inside an awaited async method propagate
        // back to the caller via ExecutionContext flow on resume, so the
        // post-call value depends on internal AsyncLocal-suppression
        // semantics that aren't part of this guard's contract. The contract
        // we care about — the delegate observes a null accessor when no
        // snapshot was built — is asserted above.
    }

    [Fact]
    public async Task Invocation_with_snapshot_overwrites_previous_current_for_delegate_scope()
    {
        var accessor = new AiRequestContextAccessor();
        var middleware = new AiRequestContextMiddleware();

        var previousContext = new AiRequestContext(
            new ClaimsPrincipal(new ClaimsIdentity()),
            CallerSubjectHash: "stale-hash",
            RequestActivity: null,
            RequestScope: new ServiceCollection().BuildServiceProvider());
        accessor.Current = previousContext;

        var ctx = BuildContextWithPrincipal(accessor, oid: "oid-fresh");

        string? observed = null;
        await middleware.Invoke(ctx, _ =>
        {
            observed = accessor.Current?.CallerSubjectHash;
            return Task.CompletedTask;
        });

        observed.Should().Be(CallerSubjectHasher.Hash("oid-fresh"));
    }

    private static FunctionContext BuildContextWithoutPrincipal(IAiRequestContextAccessor accessor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(accessor);
        var sp = services.BuildServiceProvider();

        var ctx = new TestFunctionContext();
        ctx.InstanceServices = sp;
        // No FunctionContextKeys.ClaimsPrincipal entry — TryBuildSnapshot returns null.
        return ctx;
    }

    private static FunctionContext BuildContextWithPrincipal(
        IAiRequestContextAccessor accessor,
        string oid)
    {
        var services = new ServiceCollection();
        services.AddSingleton(accessor);
        var sp = services.BuildServiceProvider();

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimNames.Oid, oid)],
            authenticationType: "Test"));

        var ctx = new TestFunctionContext();
        ctx.InstanceServices = sp;
        ctx.Items[FunctionContextKeys.ClaimsPrincipal] = principal;
        return ctx;
    }
}
