using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Tools;

/// <summary>
/// Verifies <see cref="AiToolRegistry"/>'s composition contract: every
/// returned tool is wrapped <c>raw → (SafetyAIFunction|AiConfirmFunction) → TelemetryAIFunction</c>,
/// and the <c>Kind=Confirm</c> branch uses <see cref="AiConfirmFunction"/>
/// (NOT <see cref="SafetyAIFunction"/>). Lives in Api.Tests rather than
/// Architecture.Tests because reflection-only inspection can't see the
/// instance graph the registry actually builds.
/// </summary>
public class AiToolRegistryCompositionTests
{
    private static IAiTelemetryRedactor Redactor() => new DefaultAiTelemetryRedactor(
        Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('x', 32),
            HmacPrefixLength = 12,
        }));

    private static AIFunction Tool(string name) =>
        AIFunctionFactory.Create((string input) => $"echo:{input}", name: name);

    private static AiToolRegistry BuildRegistry(params AiToolDescriptor[] descriptors) =>
        new(
            descriptors,
            new ServiceCollection().BuildServiceProvider(),
            Redactor(),
            NullLogger<SafetyAIFunction>.Instance,
            Mock.Of<IConfirmationTokenStore>(),
            NullLogger<AiConfirmFunction>.Instance,
            NullLogger<AiToolRegistry>.Instance);

    [Fact]
    public void Read_tool_is_wrapped_raw_SafetyAIFunction_TelemetryAIFunction()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "read_x",
            _ => Tool("read_x"),
            AiToolKind.Read, EntityScopeRequirement.RequiresHouseholdClaim);

        var registry = BuildRegistry(d);
        var fn = registry.GetAll().Single();

        var telemetry = fn.Should().BeOfType<TelemetryAIFunction>().Subject;
        telemetry.Inner.Should().BeOfType<SafetyAIFunction>();
    }

    [Fact]
    public void WritePreview_tool_is_wrapped_raw_SafetyAIFunction_TelemetryAIFunction()
    {
        var preview = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "preview_x",
            _ => Tool("preview_x"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "confirm_x",
            PreviewPayloadType: typeof(SamplePayload));
        var confirm = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "confirm_x",
            _ => Tool("confirm_x"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        var registry = BuildRegistry(preview, confirm);
        var previewWrap = (TelemetryAIFunction)registry.GetAll().Single(f => f.Name == "preview_x");
        previewWrap.Inner.Should().BeOfType<SafetyAIFunction>();
    }

    [Fact]
    public void Confirm_tool_is_wrapped_raw_AiConfirmFunction_TelemetryAIFunction_not_SafetyAIFunction()
    {
        var preview = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "preview_x",
            _ => Tool("preview_x"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "confirm_x",
            PreviewPayloadType: typeof(SamplePayload));
        var confirm = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "confirm_x",
            _ => Tool("confirm_x"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        var registry = BuildRegistry(preview, confirm);
        var confirmWrap = (TelemetryAIFunction)registry.GetAll().Single(f => f.Name == "confirm_x");

        confirmWrap.Inner.Should().BeOfType<AiConfirmFunction>();
        confirmWrap.Inner.Should().NotBeOfType<SafetyAIFunction>();
    }

    [Fact]
    public void Mixed_kinds_each_get_correct_decorator()
    {
        var read = new AiToolDescriptor(AiToolScopes.Diagnostics, "r", _ => Tool("r"),
            AiToolKind.Read, EntityScopeRequirement.RequiresHouseholdClaim);
        var diag = new AiToolDescriptor(AiToolScopes.Diagnostics, "d", _ => Tool("d"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);
        var preview = new AiToolDescriptor(AiToolScopes.Diagnostics, "p", _ => Tool("p"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: typeof(SamplePayload));
        var confirm = new AiToolDescriptor(AiToolScopes.Diagnostics, "c", _ => Tool("c"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        var registry = BuildRegistry(read, diag, preview, confirm);
        var byName = registry.GetAll().ToDictionary(f => f.Name);

        ((TelemetryAIFunction)byName["r"]).Inner.Should().BeOfType<SafetyAIFunction>();
        ((TelemetryAIFunction)byName["d"]).Inner.Should().BeOfType<SafetyAIFunction>();
        ((TelemetryAIFunction)byName["p"]).Inner.Should().BeOfType<SafetyAIFunction>();
        ((TelemetryAIFunction)byName["c"]).Inner.Should().BeOfType<AiConfirmFunction>();
    }

    private sealed class SamplePayload
    {
        public string EntityId { get; set; } = string.Empty;
    }
}
