using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Functions.Mcp;
using RajFinancial.Api.Services.Mcp;

namespace RajFinancial.Api.Middleware.Mcp;

/// <summary>
///     Takes the MCP routes out of the API pipeline. An MCP call has its own authentication policy
///     and limits (<see cref="McpEndpoint"/>), so nothing after this runs for it: not the API's
///     sign-in, not profile provisioning, and not the middleware that reads the whole request body.
///     Place it right after exception handling.
/// </summary>
public sealed class McpMiddleware : IFunctionsWorkerMiddleware
{
    public Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var name = context.FunctionDefinition.Name;
        if (name is not (McpFunctions.EndpointName or McpFunctions.MetadataName))
        {
            return next(context);
        }

        var http = context.GetHttpContext()
                   ?? throw new InvalidOperationException("An MCP function was invoked without an HTTP request.");

        // Not registered while the endpoint is off.
        var endpoint = context.InstanceServices.GetService<McpEndpoint>();
        if (endpoint is null)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        return endpoint.HandleAsync(http, context.InstanceServices, name == McpFunctions.MetadataName);
    }
}
