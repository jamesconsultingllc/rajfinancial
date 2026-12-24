using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     The SDK's Streamable HTTP endpoint in a small private pipeline. The Functions host has no
///     endpoint routing for application code, so <c>MapMcp</c> runs over the invocation's
///     <see cref="HttpContext"/>.
/// </summary>
internal sealed class McpProtocolPipeline(IServiceProvider rootServices)
{
    public const string Path = "/mcp-internal";

    private readonly Lazy<RequestDelegate> pipeline = new(() => Build(rootServices));

    /// <summary>
    ///     Runs the message. Returns <c>null</c>, or the type of the failure when the SDK could not read
    ///     the message and no tool had begun. Any other failure is thrown.
    /// </summary>
    public async Task<string?> RunAsync(HttpContext context, McpCallContext call)
    {
        // Set up before the guard below: a server that cannot be set up is a fault, not a bad message.
        var run = pipeline.Value;
        _ = rootServices.GetRequiredService<IOptions<McpServerOptions>>().Value;

        try
        {
            await run(context);
            return null;
        }
        // These types are what the SDK throws for a charset it does not know, or for a member that is not
        // what it expects.
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException
                                   && !call.ToolStarted
                                   && !context.RequestAborted.IsCancellationRequested)
        {
            // Its message can repeat the request, so only the type leaves here.
            return ex.GetType().Name;
        }
    }

    private static RequestDelegate Build(IServiceProvider services)
    {
        var app = new ApplicationBuilder(services);
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapMcp(Path));
        return app.Build();
    }
}
