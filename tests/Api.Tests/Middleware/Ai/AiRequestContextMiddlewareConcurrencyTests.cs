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

// AsyncLocal isolation test for IAiRequestContextAccessor (PR-A3 v5).
//
// Per plan v4 blocker #5 / round-3 critique: a naive parallel write to
// AsyncLocal pollutes the parent ExecutionContext. This test drives N
// concurrent invocations through the REAL middleware (try/finally with
// captured `previous`) using Task.Run to force ExecutionContext fork.
public class AiRequestContextMiddlewareConcurrencyTests
{
    [Fact]
    public async Task Parallel_invocations_isolate_context_per_task()
    {
        const int N = 100;
        var accessor = new AiRequestContextAccessor();
        var middleware = new AiRequestContextMiddleware();

        var tasks = Enumerable.Range(0, N).Select(i => Task.Run(async () =>
        {
            var oid = $"oid-{i:D3}";
            var ctx = BuildContext(accessor, oid);

            string? observed = null;
            await middleware.Invoke(ctx, _ =>
            {
                observed = accessor.Current?.CallerSubjectHash;
                return Task.CompletedTask;
            });

            return (Expected: CallerSubjectHasher.Hash(oid), Observed: observed);
        })).ToArray();

        var results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(r =>
            r.Observed.Should().Be(r.Expected,
                "each task must observe its own principal hash inside the middleware delegate"));

        accessor.Current.Should().BeNull(
            "middleware try/finally must restore parent ExecutionContext after WhenAll");
    }

    private static FunctionContext BuildContext(IAiRequestContextAccessor accessor, string oid)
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
