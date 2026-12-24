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

    [Fact]
    public void EntityScopeRequirement_values_are_stable_and_internal()
    {
        // Values are persisted in descriptors and surface in logs/telemetry as
        // names; renumbering would silently change meaning. Unknown stays the
        // zero sentinel that registry validation rejects.
        var enumType = typeof(EntityScopeRequirement);

        enumType.IsPublic.Should().BeFalse("safety metadata is internal to the API assembly");
        Enum.GetValues<EntityScopeRequirement>()
            .ToDictionary(v => v.ToString(), v => (int)v)
            .Should().BeEquivalentTo(new Dictionary<string, int>
            {
                [nameof(EntityScopeRequirement.Unknown)] = 0,
                [nameof(EntityScopeRequirement.None)] = 1,
                [nameof(EntityScopeRequirement.RequiresEntityClaim)] = 2,
                [nameof(EntityScopeRequirement.RequiresHouseholdClaim)] = 3,
                [nameof(EntityScopeRequirement.CallerOwned)] = 4,
            });
    }

    [Fact]
    public void CallerOwned_helpers_are_static_and_internal()
    {
        // The caller-owned checks are pure functions shared by SafetyAIFunction
        // and AiConfirmFunction; keeping them static means neither decorator
        // can hold per-request state in them.
        Type[] helpers =
        [
            typeof(CallerObjectIdVerifier),
            typeof(CallerOwnedArgumentInspector),
            typeof(CallerOwnedArgumentMatcher),
            typeof(CallerOwnedSchemaInspector),
            typeof(CallerOwnedTool),
        ];

        foreach (var helper in helpers)
        {
            helper.Namespace.Should().Be(SafetyNamespace);
            (helper.IsAbstract && helper.IsSealed).Should().BeTrue($"{helper.Name} must be a static class");
            helper.IsPublic.Should().BeFalse($"{helper.Name} must be internal");
        }
    }

    [Fact]
    public void IConfirmationTokenStore_implementations_must_reside_in_ConfirmTokens_namespace()
    {
        // PR-B invariant: token-store implementations are co-located under
        // Services.Ai.Safety.ConfirmTokens so the AC4/AC5/AC6 surface stays
        // discoverable. A new backend (Cosmos, Redis) MUST land in this folder.
        const string ConfirmTokensNamespace = SafetyNamespace + ".ConfirmTokens";
        var storeInterface = ApiAssembly.GetType(
            "RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore",
            throwOnError: false);

        storeInterface.Should().NotBeNull(
            "IConfirmationTokenStore must exist in the ConfirmTokens namespace");

        var offenders = ApiAssembly.GetTypes()
            .Where(t => storeInterface!.IsAssignableFrom(t))
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => t.Namespace is null
                || (t.Namespace != ConfirmTokensNamespace
                    && !t.Namespace.StartsWith(ConfirmTokensNamespace + ".", StringComparison.Ordinal)))
            .Select(t => t.FullName)
            .ToList();

        offenders.Should().BeEmpty(
            "every IConfirmationTokenStore implementation must reside under " +
            $"{ConfirmTokensNamespace}. Offenders: " + string.Join(", ", offenders));
    }

    [Fact]
    public void IConfirmationTokenStore_implementations_must_be_sealed()
    {
        var storeInterface = ApiAssembly.GetType(
            "RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore",
            throwOnError: false);

        storeInterface.Should().NotBeNull();

        var offenders = ApiAssembly.GetTypes()
            .Where(t => storeInterface!.IsAssignableFrom(t))
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => !t.IsSealed)
            .Select(t => t.FullName)
            .ToList();

        offenders.Should().BeEmpty(
            "every IConfirmationTokenStore implementation must be sealed. Offenders: " +
            string.Join(", ", offenders));
    }

    [Fact]
    public void IConfirmationTokenIssuer_implementations_must_reside_in_ConfirmTokens_namespace()
    {
        // PR-D1 invariant (mirrors store rule): the issuer is the sole producer
        // of AiPreview envelopes; co-locating implementations under
        // Services.Ai.Safety.ConfirmTokens keeps the AC4 surface discoverable.
        const string ConfirmTokensNamespace = SafetyNamespace + ".ConfirmTokens";
        var issuerInterface = ApiAssembly.GetType(
            "RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenIssuer",
            throwOnError: false);

        issuerInterface.Should().NotBeNull(
            "IConfirmationTokenIssuer must exist in the ConfirmTokens namespace");

        var offenders = ApiAssembly.GetTypes()
            .Where(t => issuerInterface!.IsAssignableFrom(t))
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => t.Namespace is null
                || (t.Namespace != ConfirmTokensNamespace
                    && !t.Namespace.StartsWith(ConfirmTokensNamespace + ".", StringComparison.Ordinal)))
            .Select(t => t.FullName)
            .ToList();

        offenders.Should().BeEmpty(
            "every IConfirmationTokenIssuer implementation must reside under " +
            $"{ConfirmTokensNamespace}. Offenders: " + string.Join(", ", offenders));
    }

    [Fact]
    public void IConfirmationTokenIssuer_implementations_must_be_sealed()
    {
        var issuerInterface = ApiAssembly.GetType(
            "RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenIssuer",
            throwOnError: false);

        issuerInterface.Should().NotBeNull();

        var offenders = ApiAssembly.GetTypes()
            .Where(t => issuerInterface!.IsAssignableFrom(t))
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => !t.IsSealed)
            .Select(t => t.FullName)
            .ToList();

        offenders.Should().BeEmpty(
            "every IConfirmationTokenIssuer implementation must be sealed. Offenders: " +
            string.Join(", ", offenders));
    }
}
