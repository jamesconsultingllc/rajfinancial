using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Hands an admitted JSON-RPC message to the official SDK's Streamable HTTP transport
///     (<see cref="McpProtocolPipeline"/>) as the caller, and sends its answer.
/// </summary>
internal sealed class McpTransport(McpProtocolPipeline protocol, McpRefusalLog refusals)
{
    private const string PROTOCOL_VERSION_HEADER = "MCP-Protocol-Version";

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
        string? unreadable;
        using var buffered = new MemoryStream();
        using var requestStream = new MemoryStream(body, writable: false);
        try
        {
            // The token has done its work: nothing past this point can read or forward it.
            request.Headers.Remove(HeaderNames.Authorization);
            request.PathBase = PathString.Empty;
            request.Path = McpProtocolPipeline.Path;
            request.Body = requestStream;
            request.ContentLength = body.Length;
            // Held back until the call ends, so a call that runs out of time sends nothing partial.
            response.Body = buffered;
            context.RequestServices = invocationServices;
            context.SetEndpoint(null);
            accessor.Current = new AiRequestContext(principal, subjectHash, Activity.Current, invocationServices);

            unreadable = await protocol.RunAsync(context, call);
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
        if (unreadable is not null)
        {
            refusals.Record(McpRefusalReason.UnreadableMessage, subjectHash, caller.ClientId, unreadable);
            response.Clear();
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Some errors the server answers carry an HTTP error status too; those are on record already.
        if (response.StatusCode >= StatusCodes.Status400BadRequest && !call.Recorded)
        {
            refusals.Record(McpRefusalReason.ProtocolRefused, subjectHash, caller.ClientId);
        }

        buffered.Position = 0;
        await buffered.CopyToAsync(response.Body, context.RequestAborted);
    }
}
