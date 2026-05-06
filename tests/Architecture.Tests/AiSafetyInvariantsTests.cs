using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// AI safety architectural invariants (B2 AB#649).
// ----------------------------------------------------------------------------
// Per docs/plans b2-safety-invariants and AGENTS.md provider-isolation rules:
//   1. All concrete classes under Services.Ai.Safety are sealed and non-public
//      (decorators / telemetry helpers / state). Enums + exceptions are
//      properly typed; this rule targets implementation classes only.
//   2. Safety types DO NOT depend on provider SDKs (Anthropic / OpenAI) or
//      the Functions worker host — they must work in any consumer of M.E.AI.
//   3. ROUND-5 INVARIANT: any type implementing Microsoft.Extensions.AI.IChatClient
//      under the Safety namespace MUST extend Microsoft.Extensions.AI.DelegatingChatClient.
//      Implementing IChatClient raw silently breaks GetService(serviceType, serviceKey)
//      forwarding, which UseFunctionInvocation depends on for IServiceProvider
//      discovery — DI failures would surface only at the first AI call, not at
//      compile/test time.
// ============================================================================
public class AiSafetyInvariantsTests
{
    private static readonly System.Reflection.Assembly ApiAssembly =
        typeof(IAiProviderCapabilities).Assembly;

    private const string SafetyNamespace = "RajFinancial.Api.Services.Ai.Safety";

    [Fact]
    public void Safety_classes_should_be_sealed_and_non_public()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ResideInNamespaceStartingWith(SafetyNamespace)
            .And()
            .AreClasses()
            .Should()
            .BeSealed()
            .And()
            .NotBePublic()
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "every concrete class under Services.Ai.Safety must be sealed AND non-public " +
            "(internal). Public exposure would let consumers depend on internal safety " +
            "machinery and bypass the abstractions. Offenders: " +
            string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void Safety_should_not_reference_Anthropic_sdk()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ResideInNamespaceStartingWith(SafetyNamespace)
            .ShouldNot()
            .HaveDependencyOn("Anthropic.SDK")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "safety types must remain provider-agnostic — they sit in the chat client " +
            "pipeline and run for every provider. Offenders: " +
            string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void Safety_should_not_reference_OpenAI_sdk()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ResideInNamespaceStartingWith(SafetyNamespace)
            .ShouldNot()
            .HaveDependencyOn("OpenAI")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "safety types must remain provider-agnostic. Offenders: " +
            string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void Safety_should_not_reference_Functions_worker()
    {
        var result = Types
            .InAssembly(ApiAssembly)
            .That()
            .ResideInNamespaceStartingWith(SafetyNamespace)
            .ShouldNot()
            .HaveDependencyOn("Microsoft.Azure.Functions.Worker")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "safety types must not couple to the Functions host. Offenders: " +
            string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    [Fact]
    public void IChatClient_implementations_in_safety_namespace_must_extend_DelegatingChatClient()
    {
        // ROUND-5 invariant: locks in the round-2 finding that capability/safety
        // chat clients MUST inherit DelegatingChatClient — implementing IChatClient
        // raw silently breaks GetService forwarding for IServiceProvider discovery
        // by UseFunctionInvocation. A future refactor that "simplified" the decorator
        // back to raw IChatClient would compile cleanly and fail only at runtime.
        var offenders = ApiAssembly.GetTypes()
            .Where(t => t.Namespace is not null
                && t.Namespace.StartsWith(SafetyNamespace, StringComparison.Ordinal))
            .Where(t => typeof(IChatClient).IsAssignableFrom(t))
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => !typeof(DelegatingChatClient).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        offenders.Should().BeEmpty(
            "any type under Services.Ai.Safety implementing IChatClient MUST extend " +
            "Microsoft.Extensions.AI.DelegatingChatClient. Implementing IChatClient raw " +
            "breaks GetService(serviceType, serviceKey) forwarding which UseFunctionInvocation " +
            "depends on for IServiceProvider discovery. Offenders: " +
            string.Join(", ", offenders));
    }
}
