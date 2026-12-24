using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.AspNetCore;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Hands an admitted JSON-RPC message to the official SDK's Streamable HTTP transport. The
///     Functions host has no endpoint routing for application code, so <c>MapMcp</c> runs in a small
///     private pipeline over the invocation's <see cref="HttpContext"/>.
/// </summary>
internal sealed class McpTransport(IServiceProvider rootServices, McpRefusalLog refusals)
{
    private const string INTERNAL_PATH = "/mcp-internal";
    private const string PROTOCOL_VERSION_HEADER = "MCP-Protocol-Version";

    private readonly Lazy<RequestDelegate> pipeline = new(() => BuildPipeline(rootServices));

    public async Task InvokeAsync(
        HttpContext context, byte[] body, McpCaller caller, IServiceProvider invocationServices)
    {
        // The tools learn who is calling the same way they do for Ask: one object id, nothing else
        // from the token, so neither roles nor grants travel with the call.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimNames.Oid, caller.ObjectId)], HttpHeaderNames.BearerSchemePrefix.TrimEnd()));
        var subjectHash = CallerSubjectHasher.Hash(caller.ObjectId);
        var version = context.Request.Headers[PROTOCOL_VERSION_HEADER].ToString();

        var call = invocationServices.GetRequiredService<McpCallContext>();
        call.SubjectHash = subjectHash;
        call.ClientId = caller.ClientId;
        call.ProtocolVersion = DateOnly.TryParseExact(version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? version : null;

        var request = context.Request;
        var response = context.Response;
        var (path, pathBase, requestBody, length) = (request.Path, request.PathBase, request.Body, request.ContentLength);
        var (services, endpoint, responseBody) = (context.RequestServices, context.GetEndpoint(), response.Body);
        var accessor = invocationServices.GetRequiredService<IAiRequestContextAccessor>();
        var previous = accessor.Current;
        using var buffered = new MemoryStream();
        using var requestStream = new MemoryStream(body, writable: false);
        try
        {
            // The token has done its work: nothing past this point can read or forward it.
            request.Headers.Remove(HeaderNames.Authorization);
            request.PathBase = PathString.Empty;
            request.Path = INTERNAL_PATH;
            request.Body = requestStream;
            request.ContentLength = body.Length;
            // Held back until the call ends, so a call that runs out of time sends nothing partial.
            response.Body = buffered;
            context.RequestServices = invocationServices;
            context.SetEndpoint(null);
            accessor.Current = new AiRequestContext(principal, subjectHash, Activity.Current, invocationServices);

            await pipeline.Value(context);
        }
        finally
        {
            accessor.Current = previous;
            (request.Path, request.PathBase, request.Body, request.ContentLength) = (path, pathBase, requestBody, length);
            response.Body = responseBody;
            context.RequestServices = services;
            context.SetEndpoint(endpoint);
        }

        context.RequestAborted.ThrowIfCancellationRequested();
        if (response.StatusCode >= StatusCodes.Status400BadRequest)
        {
            refusals.Record(McpRefusalReason.ProtocolRefused, subjectHash, caller.ClientId);
        }

        buffered.Position = 0;
        await buffered.CopyToAsync(response.Body, context.RequestAborted);
    }

    private static RequestDelegate BuildPipeline(IServiceProvider services)
    {
        var app = new ApplicationBuilder(services);
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapMcp(INTERNAL_PATH));
        return app.Build();
    }
}
