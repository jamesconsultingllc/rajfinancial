using System.Buffers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Answers the two MCP routes: where a request may come from, the time a call may take and the
///     shape of its body. <see cref="McpAdmission"/> decides who may call and how often, and
///     <see cref="McpTransport"/> runs the one JSON-RPC message.
/// </summary>
internal sealed partial class McpEndpoint(
    McpOptions options,
    McpAdmission admission,
    McpTransport transport,
    ILogger<McpEndpoint> logger)
{
    private static readonly SearchValues<byte> JsonWhitespace = SearchValues.Create(" \t\r\n"u8);

    public async Task HandleAsync(HttpContext context, IServiceProvider invocationServices, bool isMetadata)
    {
        if (!IsFromAllowedPlace(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var allowed = isMetadata ? HttpMethods.Get : HttpMethods.Post;
        if (!HttpMethods.Equals(context.Request.Method, allowed))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = allowed;
            return;
        }

        if (isMetadata)
        {
            await WriteMetadataAsync(context);
            return;
        }

        var clientGone = context.RequestAborted;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(clientGone);
        limit.CancelAfter(options.Timeout);
        context.RequestAborted = limit.Token;
        try
        {
            await ServeAsync(context, invocationServices);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !clientGone.IsCancellationRequested)
        {
            // Answered below.
        }
        finally
        {
            context.RequestAborted = clientGone;
        }

        if (limit.IsCancellationRequested && !clientGone.IsCancellationRequested && !context.Response.HasStarted)
        {
            LogTimedOut((int)options.Timeout.TotalSeconds);
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
        }
    }

    private bool IsFromAllowedPlace(HttpRequest request)
    {
        if (!request.Host.HasValue || !options.AllowedHosts.Contains(request.Host.Value))
        {
            return false;
        }

        return !request.Headers.TryGetValue(HeaderNames.Origin, out var origin)
               || (origin.Count == 1 && options.AllowedOrigins.Contains(origin[0]!));
    }

    private Task WriteMetadataAsync(HttpContext context) =>
        context.Response.WriteAsJsonAsync(
            new Dictionary<string, object>
            {
                ["resource"] = options.ResourceUrl,
                ["authorization_servers"] = new[] { options.AuthorizationServer },
                ["scopes_supported"] = new[] { options.RequestedScope },
                ["bearer_methods_supported"] = new[] { "header" },
            },
            context.RequestAborted);

    private async Task ServeAsync(HttpContext context, IServiceProvider invocationServices)
    {
        var caller = await admission.AdmitAsync(context);
        if (caller is null)
        {
            return;
        }

        if (!context.Request.HasJsonContentType())
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        var body = await ReadBoundedAsync(context.Request, context.RequestAborted);
        if (body is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        // One object only. A batch would be several calls under one rate-limit count.
        if (!IsOneObject(body))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        await transport.InvokeAsync(context, body, caller, invocationServices);
    }

    /// <summary>Returns <c>null</c> when the body is larger than the limit; it is never read past it.</summary>
    private async Task<byte[]?> ReadBoundedAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > options.MaxRequestBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > options.MaxRequestBodyBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }

    private static bool IsOneObject(byte[] body)
    {
        var start = body.AsSpan().IndexOfAnyExcept(JsonWhitespace);
        return start >= 0 && body[start] == (byte)'{';
    }

    [LoggerMessage(EventId = 5602, Level = LogLevel.Warning, Message = "MCP call stopped after {Seconds} seconds")]
    private partial void LogTimedOut(int seconds);
}
