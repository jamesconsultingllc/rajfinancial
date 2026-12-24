using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OllamaSharp;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>
/// Offline round trip through the real <see cref="ApplicationServicesRegistration.AddApplicationServices"/>
/// registration for the keyless native Ollama provider (AB#681). Covers only the options and
/// factory round-trip item requested in AB#668's test plan; it does not complete AB#668.
/// Synthetic in-memory configuration is bound and validated as <see cref="AiOptions"/>, and the
/// real <see cref="IChatClientFactory"/> dispatches to the registered Ollama provider. Clients are
/// only constructed: no request is sent, so no Ollama daemon, model or network is involved.
/// </summary>
public class ApplicationServicesRegistrationTests
{
    private const string OLLAMA_MODEL = "synthetic-ollama-model:1b";
    private const string FOUNDRY_MODEL = "synthetic-foundry-deployment";
    private const string OLLAMA_BASE_URL = "http://127.0.0.1:11500";

    [Fact]
    public void AddApplicationServices_resolves_keyless_Ollama_default_with_configured_model()
    {
        using var services = BuildServices(OllamaSettings(AiProviderId.Ollama));
        var factory = services.GetRequiredService<IChatClientFactory>();

        var client = factory.GetClient();

        var ollama = client.GetService<OllamaApiClient>();
        ollama.Should().NotBeNull();
        ollama!.SelectedModel.Should().Be(OLLAMA_MODEL);
    }

    [Fact]
    public void AddApplicationServices_dispatches_default_to_Foundry_and_explicit_Ollama_id_to_its_own_options()
    {
        // Foundry deliberately has no BaseUrl, so dispatch to it fails before any credential
        // is created. The default call must reach Foundry; the explicit Ollama ID must not,
        // and Foundry's distinct model would expose an options mix-up.
        var settings = OllamaSettings(AiProviderId.Foundry);
        settings["Ai:Providers:Ollama:BaseUrl"] = OLLAMA_BASE_URL;
        settings["Ai:Providers:Foundry:Model"] = FOUNDRY_MODEL;
        settings["Ai:ProviderCapabilities:Foundry:0:Model"] = FOUNDRY_MODEL;
        settings["Ai:ProviderCapabilities:Foundry:0:StructuredOutputMode"] =
            nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput);
        using var services = BuildServices(settings);
        services.GetRequiredService<IOptions<AiOptions>>().Value.DefaultProvider
            .Should().Be(AiProviderId.Foundry);
        var factory = services.GetRequiredService<IChatClientFactory>();

        var useDefault = () => factory.GetClient();

        useDefault.Should().Throw<InvalidOperationException>()
            .WithMessage("Ai:Providers:Foundry:BaseUrl is required*");

        var client = factory.GetClient(AiProviderId.Ollama);

        var ollama = client.GetService<OllamaApiClient>();
        ollama.Should().NotBeNull();
        ollama!.SelectedModel.Should().Be(OLLAMA_MODEL);
        (ollama.Uri?.AbsoluteUri).Should().Be(new Uri(OLLAMA_BASE_URL).AbsoluteUri);
    }

    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("true", new[] { "assets.get", "assets.list", "assets.summary" })]
    public void AddApplicationServices_registers_only_the_reviewed_CallerOwned_AI_tools(string? assetTools, string[] expected)
    {
        // Every production tool that uses CallerOwned is named here. The asset
        // tools are off unless their setting says otherwise.
        var settings = OllamaSettings(AiProviderId.Ollama);
        if (assetTools is not null)
        {
            settings["Ai:Tools:Assets:Enabled"] = assetTools;
        }

        using var services = BuildServices(settings);

        services.GetServices<AiToolDescriptor>()
            .Where(d => d.EntityScope == EntityScopeRequirement.CallerOwned)
            .Select(d => d.Name)
            .Should().BeEquivalentTo(expected);
    }

    private static Dictionary<string, string?> OllamaSettings(AiProviderId defaultProvider) => new()
    {
        ["Ai:DefaultProvider"] = defaultProvider.ToString(),
        ["Ai:Providers:Ollama:Model"] = OLLAMA_MODEL,
        ["Ai:ProviderCapabilities:Ollama:0:Model"] = OLLAMA_MODEL,
        ["Ai:ProviderCapabilities:Ollama:0:StructuredOutputMode"] =
            nameof(AiStructuredOutputMode.JsonModeWithValidationRetry),
        ["Ai:Safety:Confirm:Storage:Type"] = nameof(AiConfirmTokenStorageType.InMemory),
    };

    private static ServiceProvider BuildServices(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new DevelopmentHostEnvironment());
        services.AddApplicationServices(configuration);
        return services.BuildServiceProvider();
    }

    private sealed class DevelopmentHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "RajFinancial.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
