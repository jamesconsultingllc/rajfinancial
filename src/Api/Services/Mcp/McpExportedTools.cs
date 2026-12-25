using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Ai.Tools.Assets;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     The registry tools MCP clients can reach, by name. A tool is not exported because it is
///     registered: adding one here is a reviewed change, and it must be read-only and act on the
///     caller's own records only. A test holds every name here to that.
/// </summary>
internal static class McpExportedTools
{
    internal static readonly IReadOnlyList<string> Names =
        [AssetAiToolsRegistration.ListToolName, AssetAiToolsRegistration.SummaryToolName];

    internal static IEnumerable<McpServerTool> Create(
        IAiToolRegistry registry, ILogger<McpToolAudit> logger)
    {
        var tools = registry.GetByScope(AiToolScopes.Assets);
        foreach (AIFunction tool in McpExportedTools.Names.Select(name => tools.Single(t => t.Name == name)))
        {
            yield return McpServerTool.Create(
                new McpToolAudit(tool, logger),
                new McpServerToolCreateOptions { ReadOnly = true, Destructive = false, OpenWorld = false });
        }
    }
}
