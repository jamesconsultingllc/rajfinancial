using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Records each MCP tool call: tool, outcome, duration, caller hash, client and protocol version.
///     Never its arguments or its result.
/// </summary>
internal sealed partial class McpToolAudit(AIFunction inner, ILogger<McpToolAudit> logger)
    : DelegatingAIFunction(inner)
{
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        if (arguments.Services?.GetService<McpCallContext>() is { } call)
        {
            call.ToolStarted = true;
        }

        var clock = Stopwatch.StartNew();
        try
        {
            var result = await base.InvokeCoreAsync(arguments, cancellationToken);
            Record("success");
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Record("cancelled");
            throw;
        }
        catch
        {
            Record("error");
            throw;
        }

        void Record(string outcome)
        {
            var caller = arguments.Services?.GetService<McpCallContext>();
            LogToolCall(
                Name, outcome, clock.ElapsedMilliseconds,
                caller?.SubjectHash, caller?.ClientId, caller?.ProtocolVersion);
        }
    }

    [LoggerMessage(EventId = 5600, Level = LogLevel.Information,
        Message = "MCP tool call: tool={Tool} outcome={Outcome} durationMs={DurationMs} "
                  + "callerHash={CallerHash} clientId={ClientId} protocol={Protocol}")]
    private partial void LogToolCall(
        string tool, string outcome, long durationMs, string? callerHash, string? clientId, string? protocol);
}
