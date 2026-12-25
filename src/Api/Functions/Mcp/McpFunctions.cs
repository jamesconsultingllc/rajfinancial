using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using RajFinancial.Api.Middleware.Mcp;

namespace RajFinancial.Api.Functions.Mcp;

/// <summary>
///     The routes of the MCP endpoint, off unless <c>Mcp:Enabled</c> is <c>true</c>.
///     <see cref="McpMiddleware"/> answers them; a request that reaches these methods got past it,
///     and finds nothing.
/// </summary>
public class McpFunctions
{
    internal const string EndpointName = "McpEndpoint";
    internal const string MetadataName = "McpResourceMetadata";

    [Function(EndpointName)]
    public void Endpoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", "get", "delete", Route = "mcp")]
        HttpRequest request) =>
        request.HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;

    [Function(MetadataName)]
    public void ResourceMetadata(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "mcp/.well-known/oauth-protected-resource")]
        HttpRequest request) =>
        request.HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
}
