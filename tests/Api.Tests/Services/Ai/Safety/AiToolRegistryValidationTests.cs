using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// B2 (AB#649) host-level metadata gates on <see cref="AiToolRegistry"/>. Each test asserts a
/// specific safety invariant fails fast at registry construction with an actionable message,
/// so misconfigured tool descriptors cannot reach the chat-client pipeline.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class AiToolRegistryValidationTests
{
    private static IAiTelemetryRedactor Redactor() => new DefaultAiTelemetryRedactor(
        Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('x', 32),
            HmacPrefixLength = 12,
        }));

    private static IServiceProvider RootServices() => new ServiceCollection().BuildServiceProvider();

    private static AIFunction MakeTool(string name) =>
        AIFunctionFactory.Create(() => "ok", name: name);

    private static AiToolRegistry Build(params AiToolDescriptor[] descriptors) =>
        new(descriptors, RootServices(), Redactor(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SafetyAIFunction>.Instance,
            Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AiConfirmFunction>.Instance,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AiToolRegistry>.Instance);

    // The provider accepts a function name of letters, digits, underscores and dashes, at most 64.
    [Theory]
    [InlineData("assets.list")]
    [InlineData("assets list")]
    [InlineData("assets/list")]
    [InlineData("assets_list\n")]
    [InlineData("assets_list\r\n")]
    [InlineData("\nassets_list")]
    [InlineData("asséts_list")]
    [InlineData("assets_list١")]
    [InlineData("a_name_of_sixty_five_characters_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_name_the_provider_would_refuse_is_rejected(string name)
    {
        var built = false;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, name,
            _ =>
            {
                built = true;
                return MakeTool(name);
            },
            AiToolKind.Diagnostic, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*a tool name must be 1 to 64*");
        built.Should().BeFalse("the name is checked before any factory runs");
    }

    [Theory]
    [InlineData("a")]
    [InlineData("Assets_List-2")]
    [InlineData("a_name_of_sixty_four_characters_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_name_the_provider_accepts_is_accepted(string name)
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, name, _ => MakeTool(name),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);

        Build(d).Count.Should().Be(1);
    }

    [Fact]
    public void Kind_Unknown_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Unknown, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Kind=Unknown*");
    }

    [Fact]
    public void EntityScope_Unknown_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Diagnostic, EntityScopeRequirement.Unknown);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*EntityScope=Unknown*");
    }

    [Fact]
    public void Read_with_EntityScope_None_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "x", _ => MakeTool("x"),
            AiToolKind.Read, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*EntityScope=None*");
    }

    [Fact]
    public void Confirm_with_EntityScope_None_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "x_confirm", _ => MakeTool("x_confirm"),
            AiToolKind.Confirm, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*EntityScope=None*");
    }

    [Fact]
    public void WritePreview_with_EntityScope_None_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "x_preview", _ => MakeTool("x_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.None,
            ConfirmToolName: "x_confirm",
            PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*EntityScope=None*");
    }

    [Fact]
    public void WritePreview_without_ConfirmToolName_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_preview", _ => MakeTool("asset_update_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: null,
            PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*no ConfirmToolName*");
    }

    [Fact]
    public void WritePreview_without_PreviewPayloadType_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_preview", _ => MakeTool("asset_update_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "asset_update_confirm",
            PreviewPayloadType: null);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*no PreviewPayloadType*");
    }

    [Fact]
    public void WritePreview_referencing_unknown_Confirm_tool_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_preview", _ => MakeTool("asset_update_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "asset_update_confirm",
            PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*no tool by that name is registered*");
    }

    [Fact]
    public void WritePreview_referencing_non_Confirm_kind_is_rejected()
    {
        var preview = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_preview", _ => MakeTool("asset_update_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "asset_read",
            PreviewPayloadType: typeof(object));

        var read = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_read", _ => MakeTool("asset_read"),
            AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim);

        FluentActions.Invoking(() => Build(preview, read))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*expected Kind=Confirm*");
    }

    [Fact]
    public void Read_with_ConfirmToolName_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Assets, "x", _ => MakeTool("x"),
            AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "something",
            PreviewPayloadType: null);

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ConfirmToolName is only valid on Kind=WritePreview*");
    }

    [Fact]
    public void Diagnostic_with_PreviewPayloadType_is_rejected()
    {
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None,
            ConfirmToolName: null,
            PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(d))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*PreviewPayloadType is only valid on Kind=WritePreview*");
    }

    [Fact]
    public void Valid_WritePreview_Confirm_pair_is_accepted()
    {
        var preview = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_preview", _ => MakeTool("asset_update_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "asset_update_confirm",
            PreviewPayloadType: typeof(object));

        var confirm = new AiToolDescriptor(
            AiToolScopes.Assets, "asset_update_confirm", _ => MakeTool("asset_update_confirm"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        var registry = Build(preview, confirm);

        registry.Count.Should().Be(2);
    }
}
