using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// Builds <see cref="IAiToolRegistry"/>, which checks every tool, before any hosted service starts,
/// so an unsafe tool stops the host instead of failing the first AI request.
/// </summary>
/// <remarks>
/// A host that registers no tool skips this, because building the registry also creates the
/// confirmation-token store.
/// </remarks>
internal sealed class AiToolRegistryStartup(
    IEnumerable<AiToolDescriptor> tools,
    IServiceProvider services) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        if (tools.Any())
            _ = services.GetRequiredService<IAiToolRegistry>();

        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
