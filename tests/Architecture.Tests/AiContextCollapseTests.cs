using System.Linq;
using AwesomeAssertions;
using RajFinancial.Api.Middleware.Ai;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// B2 PR-A3 v5 collapse invariants (AB#649).
// ----------------------------------------------------------------------------
// PR-A3 v5 collapsed two parallel principal-resolution mechanisms (scoped
// IAiToolInvocationContext + new IAiRequestContextAccessor) into a single
// AsyncLocal-backed singleton accessor. These tests guard against accidental
// resurrection of the old types, which would reintroduce the divergence the
// collapse was designed to eliminate (and would silently break SafetyAIFunction
// because args.Services no longer resolves the deleted scoped service).
// ============================================================================
public class AiContextCollapseTests
{
    private static readonly System.Reflection.Assembly ApiAssembly =
        typeof(AiRequestContextMiddleware).Assembly;

    [Theory]
    [InlineData("RajFinancial.Api.Services.Ai.Safety.IAiToolInvocationContext")]
    [InlineData("RajFinancial.Api.Services.Ai.Safety.AiToolInvocationContext")]
    [InlineData("RajFinancial.Api.Middleware.Ai.AiInvocationContextMiddleware")]
    public void Deleted_legacy_types_must_not_be_reintroduced(string fullName)
    {
        ApiAssembly.GetType(fullName, throwOnError: false)
            .Should().BeNull(
                "PR-A3 v5 deleted {0}; it must not be resurrected without re-evaluating " +
                "the dual-mechanism risk that motivated the collapse.", fullName);
    }

    [Fact]
    public void Only_one_ai_request_context_middleware_exists()
    {
        // Narrow scope: this invariant guards the v5 collapse from
        // resurrection — the *request-context* middleware must exist
        // exactly once and the *invocation-context* middleware must not
        // come back. Other AI middlewares (rate limiting, redaction, etc.)
        // are intentionally NOT covered by this rule and may be added
        // freely under RajFinancial.Api.Middleware.Ai.
        var middlewareTypes = ApiAssembly.GetTypes()
            .Where(t => t.Namespace == "RajFinancial.Api.Middleware.Ai"
                        && t.Name.EndsWith("Middleware", System.StringComparison.Ordinal)
                        && !t.IsAbstract)
            .Select(t => t.FullName)
            .ToArray();

        middlewareTypes.Should().Contain(
            "RajFinancial.Api.Middleware.Ai.AiRequestContextMiddleware",
            "AiRequestContextMiddleware is the sole request-context middleware after the v5 collapse.");
        middlewareTypes.Should().NotContain(
            "RajFinancial.Api.Middleware.Ai.AiInvocationContextMiddleware",
            "the legacy invocation-context middleware was deleted in v5 and must not be reintroduced.");
    }
}
