using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.RateLimit;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// <see cref="ExceptionMiddleware"/> under <c>ConfigureFunctionsWebApplication</c>, the host model
/// the API runs in. There <c>HttpRequestData.CreateResponse()</c> wraps the one
/// <see cref="HttpContext.Response"/> of the request, so whatever the function set on its own
/// response before it threw (status, <c>Set-Cookie</c>, a partial body) is still there when the
/// error response is built. These tests use the SDK's own ASP.NET Core request data over a
/// <see cref="DefaultHttpContext"/>.
/// </summary>
public class ExceptionMiddlewareAspNetCoreTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string SET_COOKIE = "Set-Cookie";
    private const string FUNCTION_HEADER = "X-Function-Header";

    private static DefaultHttpContext CreateHttpContext() => new() { Response = { Body = new MemoryStream() } };

    /// <summary>Plays a function that started its own response and then threw.</summary>
    private static async Task StartOwnResponseThenThrow(FunctionContext context, System.Exception thrown)
    {
        var request = (await context.GetHttpRequestDataAsync())!;
        var response = request.CreateResponse(HttpStatusCode.Created);
        response.Headers.Add(SET_COOKIE, "session=leaked");
        response.Headers.Add(FUNCTION_HEADER, "1");
        await response.Body.WriteAsync("{\"partial\":"u8.ToArray());
        throw thrown;
    }

    private static async Task<JsonDocument> ReadHttpBodyAsync(HttpContext httpContext)
    {
        httpContext.Response.Body.Position = 0;
        return await JsonDocument.ParseAsync(httpContext.Response.Body);
    }

    [Fact]
    public async Task CreateResponse_UnderAspNetCoreIntegration_WrapsTheSingleHttpResponse()
    {
        var httpContext = CreateHttpContext();
        var (context, _) = CreateAspNetCoreContext(httpContext);
        var request = (await context.GetHttpRequestDataAsync())!;

        var first = request.CreateResponse(HttpStatusCode.Created);
        first.Headers.Add(SET_COOKIE, "session=leaked");
        var second = request.CreateResponse();

        second.StatusCode.Should().Be(HttpStatusCode.Created, "both wrap the same HttpContext.Response");
        second.Headers.Contains(SET_COOKIE).Should().BeTrue();
        context.GetHttpContext().Should().BeSameAs(httpContext);
    }

    [Fact]
    public async Task Invoke_WhenFunctionStartedItsOwnResponse_ClearsItBeforeWritingTheError()
    {
        var httpContext = CreateHttpContext();
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, CreateMemoryPackNegotiatingFactory());

        await middleware.Invoke(context, ctx => StartOwnResponseThenThrow(ctx, new NotFoundException(ERROR_CODE, ERROR_MESSAGE)));

        invocationResult().Should().BeAssignableTo<HttpResponseData>()
            .Which.StatusCode.Should().Be(HttpStatusCode.NotFound);
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        httpContext.Response.Headers.Should().NotContainKey(SET_COOKIE, "nothing the function set may survive");
        httpContext.Response.Headers.Should().NotContainKey(FUNCTION_HEADER);
        httpContext.Response.Headers.ContentType.ToString().Should().Be(SerializationFactory.JsonContentType);
        using var json = await ReadHttpBodyAsync(httpContext);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
    }

    [Fact]
    public async Task Invoke_WhenErrorWriteFailsMidway_ClearsAgainBeforeTheFallback()
    {
        var httpContext = CreateHttpContext();
        httpContext.Response.Body = new FailingMidWriteStream(failures: 1);
        var (context, _) = CreateAspNetCoreContext(httpContext);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new RateLimitedException(TimeSpan.FromSeconds(30), storeUnavailable: false, RateLimitWindow.Minute);

        await middleware.Invoke(context, _ => throw thrown);

        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        httpContext.Response.Headers.Should().NotContainKey(HttpHeaderNames.RetryAfter,
            "the failed 429's headers must not leak into the fallback 500");
        using var json = await ReadHttpBodyAsync(httpContext);
        json.RootElement.GetProperty("code").GetString().Should().Be(MiddlewareErrorCodes.InternalError,
            "the half-written 429 body is discarded, not prefixed to the fallback");
    }

    [Fact]
    public async Task Invoke_WhenResponseHasAlreadyStarted_LogsItAndRethrowsOriginal()
    {
        var httpContext = CreateHttpContext();
        httpContext.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<NotFoundException>(
                "headers are already on the wire, so the only honest outcome is a failed invocation"))
            .Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
        logger.VerifyLogged(LogLevel.Error, RESPONSE_ALREADY_STARTED_EVENT_ID);
        logger.VerifyNotLogged(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
    }

    /// <summary>A response whose headers have been sent.</summary>
    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
