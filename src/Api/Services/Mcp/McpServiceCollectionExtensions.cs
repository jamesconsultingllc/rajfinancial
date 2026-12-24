using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RajFinancial.Api.Services.Ai.Tools;

namespace RajFinancial.Api.Services.Mcp;

internal static class McpServiceCollectionExtensions
{
    /// <summary>Service key of the signing keys for MCP tokens, apart from the API's.</summary>
    internal const string SigningKeysKey = "mcp";

    /// <summary>
    ///     Registers the MCP endpoint, or nothing at all while <c>Mcp:Enabled</c> is not <c>true</c>.
    ///     Call after the application services: it uses the tool registry and the rate-limit store.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is on and a setting is missing or unusable.</exception>
    internal static IServiceCollection AddMcpEndpoint(this IServiceCollection services, IConfiguration configuration)
    {
        if (!McpOptions.IsEnabled(configuration))
        {
            return services;
        }

        var options = McpOptions.Read(configuration);
        services.AddSingleton(options);
        services.TryAddKeyedSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
            SigningKeysKey,
            (_, _) => new ConfigurationManager<OpenIdConnectConfiguration>(
                options.MetadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true }));
        services.AddSingleton(provider => new McpTokenValidator(
            options,
            provider.GetRequiredKeyedService<IConfigurationManager<OpenIdConnectConfiguration>>(SigningKeysKey),
            provider.GetRequiredService<McpRefusalLog>()));
        services.AddSingleton<McpRefusalLog>();
        services.AddSingleton<McpAdmission>();
        services.AddSingleton<McpTransport>();
        services.AddSingleton<McpEndpoint>();
        services.AddScoped<McpCallContext>();

        services.AddRouting();
        services.AddMcpServer()
            .WithHttpTransport(transport => transport.Stateless = true);
        services.AddOptions<McpServerOptions>().Configure<IAiToolRegistry, ILoggerFactory, McpRefusalLog>(
            (server, registry, loggers, refusals) =>
            {
                // The SDK answers a call of a tool that does not exist itself; it is only recorded here.
                server.Filters.Request.CallToolFilters.Add(next => (request, cancellationToken) =>
                {
                    if (request.MatchedPrimitive is null)
                    {
                        var call = request.Services?.GetService<McpCallContext>();
                        refusals.RecordUnknownTool(call?.SubjectHash, call?.ClientId);
                    }

                    return next(request, cancellationToken);
                });
                server.ServerInfo = new Implementation { Name = "rajfinancial", Version = "1.0.0" };
                // Tools run in the invocation's own scope.
                server.ScopeRequests = false;
                server.ToolCollection =
                    [.. McpExportedTools.Create(registry, loggers.CreateLogger<McpToolAudit>())];
            });

        // The SDK's own logs can carry message content; the endpoint keeps its own audit.
        services.Configure<LoggerFilterOptions>(filters =>
            filters.Rules.Add(new LoggerFilterRule(null, "ModelContextProtocol", LogLevel.None, null)));

        return services;
    }
}
