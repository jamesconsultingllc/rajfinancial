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

namespace RajFinancial.Api.Tests.Services.Ai.Tools;

[Collection(AiTestCollections.ToolTelemetry)]
public class AiToolRegistryTests
{
    private static IAiTelemetryRedactor BuildRedactor() => new DefaultAiTelemetryRedactor(
        Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('x', 32),
            HmacPrefixLength = 12,
        }));

    private static Microsoft.Extensions.Logging.ILogger<SafetyAIFunction> BuildSafetyLogger() =>
        NullLogger<SafetyAIFunction>.Instance;

    private static IServiceProvider RootServices() => new ServiceCollection().BuildServiceProvider();

    // Single helper for every test that builds a registry: hides the
    // boilerplate of an empty IConfirmationTokenStore mock + null confirm
    // logger so call sites focus on what actually varies (the descriptor
    // list). Round 13 readability fix.
    private static AiToolRegistry BuildRegistry(IReadOnlyList<AiToolDescriptor> descriptors) =>
        new(descriptors, RootServices(), BuildRedactor(), BuildSafetyLogger(),
            Mock.Of<IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance,
            NullLogger<AiToolRegistry>.Instance);

    private static AIFunction MakeTool(string name) =>
        AIFunctionFactory.Create((string input) => $"echo:{input}", name: name);

    private static AiToolDescriptor Diag(string scope, string name, Func<IServiceProvider, AIFunction> factory) =>
        new(scope, name, factory, AiToolKind.Diagnostic, EntityScopeRequirement.None);

    [Fact]
    public void Empty_descriptors_yields_empty_registry()
    {
        var registry = BuildRegistry([]);

        registry.IsEmpty.Should().BeTrue();
        registry.Count.Should().Be(0);
        registry.GetAll().Should().BeEmpty();
        registry.GetByScope(AiToolScopes.Diagnostics).Should().BeEmpty();
    }

    [Fact]
    public void Registers_tools_and_groups_by_scope()
    {
        var d1 = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));
        var d2 = Diag(AiToolScopes.Diagnostics, "diag_echo", _ => MakeTool("diag_echo"));
        var d3 = Diag(AiToolScopes.Assets, "assets_summary", _ => MakeTool("assets_summary"));

        var registry = BuildRegistry([d1, d2, d3]);

        registry.IsEmpty.Should().BeFalse();
        registry.Count.Should().Be(3);
        registry.GetAll().Select(t => t.Name).Should().Equal("diag_ping", "diag_echo", "assets_summary");
        registry.GetByScope(AiToolScopes.Diagnostics).Select(t => t.Name).Should().Equal("diag_ping", "diag_echo");
        registry.GetByScope(AiToolScopes.Assets).Select(t => t.Name).Should().Equal("assets_summary");
    }

    [Fact]
    public void Wraps_each_tool_in_TelemetryAIFunction()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));
        var registry = BuildRegistry([d]);

        registry.GetAll().Single().Should().BeOfType<TelemetryAIFunction>();
    }

    [Fact]
    public void Duplicate_scope_and_name_throws()
    {
        var d1 = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));
        var d2 = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));

        var act = () => BuildRegistry([d1, d2]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Duplicate AI tool registration*");
    }

    // The model and the function invoker know a tool by its name alone.
    [Theory]
    [InlineData("ping", "ping")]
    [InlineData("ping", "Ping")]
    public void Same_name_in_different_scopes_throws(string first, string second)
    {
        var d1 = Diag(AiToolScopes.Diagnostics, first, _ => MakeTool(first));
        var d2 = Diag(AiToolScopes.Assets, second, _ => MakeTool(second));

        var act = () => BuildRegistry([d1, d2]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Duplicate AI tool registration*");
    }

    [Fact]
    public void Factory_returning_null_throws()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => null!);

        var act = () => BuildRegistry([d]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*returned null*");
    }

    [Fact]
    public void Factory_producing_mismatched_name_throws()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("not_ping"));

        var act = () => BuildRegistry([d]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*AIFunction.Name='not_ping'*registered as 'diag_ping'*");
    }

    [Fact]
    public void Factory_invoked_exactly_once_per_descriptor()
    {
        var calls = 0;
        var d = Diag(
            AiToolScopes.Diagnostics,
            "diag_ping",
            _ => { Interlocked.Increment(ref calls); return MakeTool("diag_ping"); });

        var registry = BuildRegistry([d]);

        // Multiple reads of the snapshot must not re-invoke the factory.
        _ = registry.GetAll();
        _ = registry.GetByScope(AiToolScopes.Diagnostics);

        calls.Should().Be(1);
    }

    [Fact]
    public void Empty_or_whitespace_scope_throws()
    {
        var d = Diag(" ", "ping", _ => MakeTool("ping"));
        var act2 = () => BuildRegistry([d]);
        act2.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void GetByScope_with_unknown_scope_returns_empty()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));
        var registry = BuildRegistry([d]);

        registry.GetByScope("nonexistent").Should().BeEmpty();
    }

    private static AiToolDescriptor Read(string scope, string name, Func<IServiceProvider, AIFunction> factory) =>
        new(scope, name, factory, AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim);

    private static AiToolDescriptor WritePreview(string scope, string name, string confirmToolName, Func<IServiceProvider, AIFunction> factory) =>
        new(scope, name, factory, AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: confirmToolName, PreviewPayloadType: typeof(object));

    private static AiToolDescriptor Confirm(string scope, string name, Func<IServiceProvider, AIFunction> factory) =>
        new(scope, name, factory, AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

    [Fact]
    public void GetModelVisibleTools_empty_registry_returns_empty()
    {
        var registry = BuildRegistry([]);

        registry.GetModelVisibleTools().Should().BeEmpty();
    }

    [Fact]
    public void GetModelVisibleTools_includes_Read_WritePreview_and_Diagnostic()
    {
        var read = Read(AiToolScopes.Assets, "assets_list", _ => MakeTool("assets_list"));
        var preview = WritePreview(AiToolScopes.Assets, "asset_update_preview", "asset_update_confirm",
            _ => MakeTool("asset_update_preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset_update_confirm", _ => MakeTool("asset_update_confirm"));
        var diag = Diag(AiToolScopes.Diagnostics, "diag_ping", _ => MakeTool("diag_ping"));

        var registry = BuildRegistry([read, preview, confirm, diag]);

        registry.GetModelVisibleTools().Select(t => t.Name).Should().Equal(
            "assets_list", "asset_update_preview", "diag_ping");
    }

    [Fact]
    public void GetModelVisibleTools_excludes_Confirm_kind_tools()
    {
        var preview = WritePreview(AiToolScopes.Assets, "asset_update_preview", "asset_update_confirm",
            _ => MakeTool("asset_update_preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset_update_confirm", _ => MakeTool("asset_update_confirm"));

        var registry = BuildRegistry([preview, confirm]);

        registry.GetAll().Should().HaveCount(2);
        registry.GetModelVisibleTools().Select(t => t.Name).Should().BeEquivalentTo("asset_update_preview");
        registry.GetModelVisibleTools().Should().NotContain(t => t.Name == "asset_update_confirm");
    }

    [Fact]
    public void GetModelVisibleTools_returns_TelemetryAIFunction_wrapped_instances()
    {
        var read = Read(AiToolScopes.Assets, "assets_list", _ => MakeTool("assets_list"));
        var registry = BuildRegistry([read]);

        registry.GetModelVisibleTools().Single().Should().BeOfType<TelemetryAIFunction>();
    }

    [Fact]
    public void Constructor_throws_when_two_WritePreviews_in_same_scope_reference_same_Confirm()
    {
        // Two distinct WritePreview tools in the same scope both naming
        // the same ConfirmToolName would otherwise blow up the
        // confirmToPartnerPreview ToDictionary with a generic
        // "An item with the same key has already been added" error at
        // startup. Validation must catch this with an actionable message.
        var previewA = WritePreview(AiToolScopes.Assets, "asset_updateA_preview", "asset_shared_confirm",
            _ => MakeTool("asset_updateA_preview"));
        var previewB = WritePreview(AiToolScopes.Assets, "asset_updateB_preview", "asset_shared_confirm",
            _ => MakeTool("asset_updateB_preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset_shared_confirm", _ => MakeTool("asset_shared_confirm"));

        Action act = () => BuildRegistry([previewA, previewB, confirm]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Multiple WritePreview tools*asset_shared_confirm*asset_updateA_preview*asset_updateB_preview*");
    }

    [Fact]
    public void Constructor_throws_when_Confirm_tool_is_orphan_with_no_referencing_WritePreview()
    {
        // An orphan Confirm — registered but no WritePreview in the same scope
        // names it via ConfirmToolName — must fail in ValidateDescriptorMetadata
        // BEFORE any factory is invoked. Without the orphan check, the failure
        // is deferred to BuildGuardedFunction at descriptor-iteration time,
        // which happens AFTER raw factories have already been called and
        // potentially produced side effects (resolving services, opening
        // connections). Catch it up-front with an actionable message.
        var orphanConfirm = Confirm(AiToolScopes.Assets, "asset_orphan_confirm",
            _ => MakeTool("asset_orphan_confirm"));

        Action act = () => BuildRegistry([orphanConfirm]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Orphan Confirm tool*asset_orphan_confirm*");
    }
}
