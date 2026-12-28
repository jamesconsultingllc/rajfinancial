using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>AI tools are checked as the host starts, not on the first AI request.</summary>
public class AiToolStartupTests
{
    private const string TOOL = "read_sample";

    [Fact]
    public async Task Host_does_not_start_with_an_invalid_caller_owned_tool()
    {
        var otherServiceStarted = false;
        using var host = BuildHost(services =>
        {
            AddCallerOwnedTool(services, _ => AIFunctionFactory.Create((string ownerId) => ownerId, TOOL));
            services.AddSingleton<IHostedService>(new Probe(() => otherServiceStarted = true));
        });

        var start = () => host.StartAsync();

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{TOOL}*");
        otherServiceStarted.Should().BeFalse("nothing may serve requests beside an unsafe tool");
    }

    [Fact]
    public async Task Host_starts_with_a_valid_caller_owned_tool_built_once()
    {
        var built = 0;
        using var host = BuildHost(services => AddCallerOwnedTool(services, _ =>
        {
            built++;
            return CallerOwnedTool.Create((VerifiedCaller caller) => caller.ObjectId.ToString(), TOOL);
        }));

        await host.StartAsync();

        built.Should().Be(1);
        host.Services.GetRequiredService<IAiToolRegistry>().Should().NotBeNull();
        built.Should().Be(1, "startup and requests share one registry");
        await host.StopAsync();
    }

    [Fact]
    public async Task Host_without_tools_starts_when_the_confirmation_store_cannot_be_created()
    {
        using var host = BuildHost(_ => { }, new Dictionary<string, string?>
        {
            [StorageConfigurationKeys.ConfirmStorageType] = nameof(AiConfirmTokenStorageType.Azure),
            [StorageConfigurationKeys.ConfirmConnectionStringName] = "SyntheticMissingConnection",
            [StorageConfigurationKeys.ConfirmTableName] = "SyntheticTokens",
        });

        await host.StartAsync();
        await host.StopAsync();

        var resolve = () => host.Services.GetRequiredService<IAiToolRegistry>();
        resolve.Should().Throw<InvalidOperationException>("otherwise the start proved nothing")
            .WithMessage("*SyntheticMissingConnection*");
    }

    private static void AddCallerOwnedTool(IServiceCollection services, Func<IServiceProvider, AIFunction> factory) =>
        services.AddAiTool(
            AiToolScopes.Diagnostics, TOOL, AiToolKind.Read, EntityScopeRequirement.CallerOwned, factory);

    private static IHost BuildHost(
        Action<IServiceCollection> configure, Dictionary<string, string?>? overrides = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [RequiredAiSettings.DefaultProviderKey] = nameof(AiProviderId.Ollama),
            ["Ai:Providers:Ollama:Model"] = "synthetic-model",
            ["Ai:ProviderCapabilities:Ollama:0:Model"] = "synthetic-model",
            ["Ai:ProviderCapabilities:Ollama:0:StructuredOutputMode"] =
                nameof(AiStructuredOutputMode.JsonModeWithValidationRetry),
            [StorageConfigurationKeys.ConfirmStorageType] = nameof(AiConfirmTokenStorageType.InMemory),
            [StorageConfigurationKeys.RateLimitEnabled] = "false",
        });
        if (overrides is not null)
            builder.Configuration.AddInMemoryCollection(overrides);
        // First, as the Functions worker registers its own hosted service before the application's.
        configure(builder.Services);
        builder.Services.AddApplicationServices(builder.Configuration);
        return builder.Build();
    }

    private sealed class Probe(Action started) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            started();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
