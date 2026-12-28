using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RajFinancial.Api.Services.Ai.Tools;

namespace RajFinancial.Api.Services.Mcp;

internal static class McpServiceCollectionExtensions
{
    /// <summary>Service key of the signing keys for MCP tokens, apart from the API's.</summary>
    internal const string SigningKeysKey = "mcp";

    // How long one fetch of the discovery document or the keys may take: well within a request's own
    // time, so that an issuer that does not answer is recorded as such.
    private static readonly TimeSpan DocumentTimeout = TimeSpan.FromSeconds(10);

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
                new HttpDocumentRetriever(new HttpClient { Timeout = DocumentTimeout }) { RequireHttps = true }));
        services.AddSingleton(provider => new McpSigningKeys(
            provider.GetRequiredKeyedService<IConfigurationManager<OpenIdConnectConfiguration>>(SigningKeysKey),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<McpTokenValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<McpRefusalLog>();
        services.AddSingleton<McpAdmission>();
        services.AddSingleton<McpProtocolPipeline>();
        services.AddSingleton<McpTransport>();
        services.AddSingleton<McpEndpoint>();
        services.AddScoped<McpCallContext>();

        services.AddRouting();
        services.AddMcpServer()
            .WithHttpTransport(transport => transport.Stateless = true);
        services.AddOptions<McpServerOptions>().Configure<IAiToolRegistry, ILoggerFactory, McpRefusalLog>(
            (server, registry, loggers, refusals) =>
            {
                RecordUnknownTools(server, refusals);
                RecordProtocolErrors(server, refusals);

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

    // The SDK answers a call of a tool that does not exist itself; it is only recorded here.
    private static void RecordUnknownTools(McpServerOptions server, McpRefusalLog refusals) =>
        server.Filters.Request.CallToolFilters.Add(next => (request, cancellationToken) =>
        {
            if (request.MatchedPrimitive is null)
            {
                var call = request.Services?.GetService<McpCallContext>();
                refusals.RecordUnknownTool(call?.SubjectHash, call?.ClientId);
                if (call is not null)
                {
                    call.Recorded = true;
                }
            }

            return next(request, cancellationToken);
        });

    // The SDK turns a failure to handle a message into an error answer and keeps no record we read.
    private static void RecordProtocolErrors(McpServerOptions server, McpRefusalLog refusals) =>
        server.Filters.Message.IncomingFilters.Add(next => async (message, cancellationToken) =>
        {
            try
            {
                await next(message, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                var call = message.Services?.GetService<McpCallContext>();
                // Only the SDK's own errors and JSON it cannot bind are the caller's doing.
                if (ex is not (McpException or JsonException))
                {
                    refusals.RecordFault(ex.GetType().Name);
                }
                else if (call?.Recorded != true)
                {
                    refusals.Record(
                        McpRefusalReason.ProtocolError, call?.SubjectHash, call?.ClientId, ex.GetType().Name);
                    if (call is not null)
                    {
                        call.Recorded = true;
                    }
                }

                throw;
            }
        });
}
