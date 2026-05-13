using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;

namespace RajFinancial.Api.Tests.Services.Ai.Tools;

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

    private static AIFunction MakeTool(string name) =>
        AIFunctionFactory.Create((string input) => $"echo:{input}", name: name);

    private static AiToolDescriptor Diag(string scope, string name, Func<IServiceProvider, AIFunction> factory) =>
        new(scope, name, factory, AiToolKind.Diagnostic, EntityScopeRequirement.None);

    [Fact]
    public void Empty_descriptors_yields_empty_registry()
    {
        var registry = new AiToolRegistry([], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.IsEmpty.Should().BeTrue();
        registry.Count.Should().Be(0);
        registry.GetAll().Should().BeEmpty();
        registry.GetByScope(AiToolScopes.Diagnostics).Should().BeEmpty();
    }

    [Fact]
    public void Registers_tools_and_groups_by_scope()
    {
        var d1 = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));
        var d2 = Diag(AiToolScopes.Diagnostics, "diag.echo", _ => MakeTool("diag.echo"));
        var d3 = Diag(AiToolScopes.Assets, "assets.summary", _ => MakeTool("assets.summary"));

        var registry = new AiToolRegistry([d1, d2, d3], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.IsEmpty.Should().BeFalse();
        registry.Count.Should().Be(3);
        registry.GetAll().Select(t => t.Name).Should().Equal("diag.ping", "diag.echo", "assets.summary");
        registry.GetByScope(AiToolScopes.Diagnostics).Select(t => t.Name).Should().Equal("diag.ping", "diag.echo");
        registry.GetByScope(AiToolScopes.Assets).Select(t => t.Name).Should().Equal("assets.summary");
    }

    [Fact]
    public void Wraps_each_tool_in_TelemetryAIFunction()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));
        var registry = new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.GetAll().Single().Should().BeOfType<TelemetryAIFunction>();
    }

    [Fact]
    public void Duplicate_scope_and_name_throws()
    {
        var d1 = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));
        var d2 = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));

        var act = () => new AiToolRegistry([d1, d2], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Duplicate AI tool registration*");
    }

    [Fact]
    public void Same_name_in_different_scopes_is_allowed()
    {
        var d1 = Diag(AiToolScopes.Diagnostics, "ping", _ => MakeTool("ping"));
        var d2 = Diag(AiToolScopes.Assets, "ping", _ => MakeTool("ping"));

        var registry = new AiToolRegistry([d1, d2], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.Count.Should().Be(2);
    }

    [Fact]
    public void Factory_returning_null_throws()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => null!);

        var act = () => new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>().WithMessage("*returned null*");
    }

    [Fact]
    public void Factory_producing_mismatched_name_throws()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("not_ping"));

        var act = () => new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*AIFunction.Name='not_ping'*registered as 'diag.ping'*");
    }

    [Fact]
    public void Factory_invoked_exactly_once_per_descriptor()
    {
        var calls = 0;
        var d = Diag(
            AiToolScopes.Diagnostics,
            "diag.ping",
            _ => { Interlocked.Increment(ref calls); return MakeTool("diag.ping"); });

        var registry = new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        // Multiple reads of the snapshot must not re-invoke the factory.
        _ = registry.GetAll();
        _ = registry.GetByScope(AiToolScopes.Diagnostics);

        calls.Should().Be(1);
    }

    [Fact]
    public void Empty_or_whitespace_scope_throws()
    {
        var d = Diag(" ", "ping", _ => MakeTool("ping"));
        var act2 = () => new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);
        act2.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void GetByScope_with_unknown_scope_returns_empty()
    {
        var d = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));
        var registry = new AiToolRegistry([d], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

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
        var registry = new AiToolRegistry([], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.GetModelVisibleTools().Should().BeEmpty();
    }

    [Fact]
    public void GetModelVisibleTools_includes_Read_WritePreview_and_Diagnostic()
    {
        var read = Read(AiToolScopes.Assets, "assets.list", _ => MakeTool("assets.list"));
        var preview = WritePreview(AiToolScopes.Assets, "asset.update.preview", "asset.update.confirm",
            _ => MakeTool("asset.update.preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset.update.confirm", _ => MakeTool("asset.update.confirm"));
        var diag = Diag(AiToolScopes.Diagnostics, "diag.ping", _ => MakeTool("diag.ping"));

        var registry = new AiToolRegistry([read, preview, confirm, diag], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.GetModelVisibleTools().Select(t => t.Name).Should().Equal(
            "assets.list", "asset.update.preview", "diag.ping");
    }

    [Fact]
    public void GetModelVisibleTools_excludes_Confirm_kind_tools()
    {
        var preview = WritePreview(AiToolScopes.Assets, "asset.update.preview", "asset.update.confirm",
            _ => MakeTool("asset.update.preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset.update.confirm", _ => MakeTool("asset.update.confirm"));

        var registry = new AiToolRegistry([preview, confirm], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        registry.GetAll().Should().HaveCount(2);
        registry.GetModelVisibleTools().Select(t => t.Name).Should().BeEquivalentTo("asset.update.preview");
        registry.GetModelVisibleTools().Should().NotContain(t => t.Name == "asset.update.confirm");
    }

    [Fact]
    public void GetModelVisibleTools_returns_TelemetryAIFunction_wrapped_instances()
    {
        var read = Read(AiToolScopes.Assets, "assets.list", _ => MakeTool("assets.list"));
        var registry = new AiToolRegistry([read], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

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
        var previewA = WritePreview(AiToolScopes.Assets, "asset.updateA.preview", "asset.shared.confirm",
            _ => MakeTool("asset.updateA.preview"));
        var previewB = WritePreview(AiToolScopes.Assets, "asset.updateB.preview", "asset.shared.confirm",
            _ => MakeTool("asset.updateB.preview"));
        var confirm = Confirm(AiToolScopes.Assets, "asset.shared.confirm", _ => MakeTool("asset.shared.confirm"));

        Action act = () => new AiToolRegistry([previewA, previewB, confirm], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Multiple WritePreview tools*asset.shared.confirm*asset.updateA.preview*asset.updateB.preview*");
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
        var orphanConfirm = Confirm(AiToolScopes.Assets, "asset.orphan.confirm",
            _ => MakeTool("asset.orphan.confirm"));

        Action act = () => new AiToolRegistry([orphanConfirm], RootServices(), BuildRedactor(), BuildSafetyLogger(), Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(), NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Orphan Confirm tool*asset.orphan.confirm*");
    }
}
