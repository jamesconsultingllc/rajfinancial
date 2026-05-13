using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// AiConfirmFunction architectural invariants (B2 PR-D2 / AB#669).
// ----------------------------------------------------------------------------
// AiConfirmFunction is the *only* execution path for AiToolKind.Confirm tools.
// Its presence, sealing, and namespace placement are part of the AC4/AC5
// safety surface and must be guarded against accidental refactors.
// ============================================================================
public class AiConfirmFunctionInvariantsTests
{
    private static readonly System.Reflection.Assembly ApiAssembly =
        typeof(AiConfirmFunction).Assembly;

    private const string SafetyNamespace = "RajFinancial.Api.Services.Ai.Safety";

    [Fact]
    public void AiConfirmFunction_must_be_sealed()
    {
        typeof(AiConfirmFunction).IsSealed.Should().BeTrue(
            "AiConfirmFunction is the AC4/AC5 execution guard and must not be subclassed");
    }

    [Fact]
    public void AiConfirmFunction_must_live_in_AiSafety_namespace()
    {
        typeof(AiConfirmFunction).Namespace.Should().Be(SafetyNamespace,
            "AiConfirmFunction is part of the AI safety surface and must be co-located with " +
            "SafetyAIFunction / AiSafetyTelemetry under " + SafetyNamespace);
    }

    [Fact]
    public void AiConfirmFunction_must_be_internal()
    {
        // The class is composed by AiToolRegistry; no caller outside the Api
        // assembly should construct it directly. Mirrors SafetyAIFunction.
        typeof(AiConfirmFunction).IsVisible.Should().BeFalse(
            "AiConfirmFunction must be internal — only AiToolRegistry composes it");
    }

    [Fact]
    public void AiConfirmArgumentNames_must_be_static_class()
    {
        var type = ApiAssembly.GetType(
            SafetyNamespace + ".AiConfirmArgumentNames",
            throwOnError: false);

        type.Should().NotBeNull("AiConfirmArgumentNames must exist under " + SafetyNamespace);
        (type!.IsAbstract && type.IsSealed).Should().BeTrue(
            "AiConfirmArgumentNames holds the locked security-arg key constants and must be a static class " +
            "(abstract + sealed) per the No-Magic-Strings convention in AGENTS.md");
    }
}
