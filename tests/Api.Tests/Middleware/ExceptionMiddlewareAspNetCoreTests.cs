using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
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
/// <see cref="HttpContext.Response"/> of the request, so a status or header the function set
/// before it threw is still there when the error response is built. These tests use the SDK's own
/// ASP.NET Core request data over a <see cref="DefaultHttpContext"/> whose response behaves as
/// Kestrel's does (<see cref="KestrelLikeResponse"/>): the first body write sends the headers and
/// starts the response, after which nothing can be cleared or replaced.
/// </summary>
public class ExceptionMiddlewareAspNetCoreTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string SET_COOKIE = "Set-Cookie";
    private const string FUNCTION_HEADER = "X-Function-Header";

    /// <summary>Plays a function that set a status and headers on its own response and then threw.</summary>
    private static async Task SetStatusAndHeadersThenThrow(FunctionContext context, System.Exception thrown)
    {
        var request = (await context.GetHttpRequestDataAsync())!;
        var response = request.CreateResponse(HttpStatusCode.Created);
        response.Headers.Add(SET_COOKIE, "session=leaked");
        response.Headers.Add(FUNCTION_HEADER, "1");
        throw thrown;
    }

    /// <summary>Plays a function that wrote part of its body, which starts the response, and then threw.</summary>
    private static async Task WriteBodyThenThrow(FunctionContext context, System.Exception thrown)
    {
        var request = (await context.GetHttpRequestDataAsync())!;
        var response = request.CreateResponse(HttpStatusCode.OK);
        await response.Body.WriteAsync("{\"partial\":"u8.ToArray());
        throw thrown;
    }

    private static async Task<JsonDocument> ReadBodyAsync(KestrelLikeResponse response)
    {
        using var body = new MemoryStream(response.Written.ToArray());
        return await JsonDocument.ParseAsync(body);
    }

    [Fact]
    public async Task CreateResponse_UnderAspNetCoreIntegration_WrapsTheSingleHttpResponse()
    {
        var (httpContext, _) = KestrelLikeResponse.CreateHttpContext();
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
    public async Task BodyWrite_UnderAspNetCoreIntegration_StartsTheResponse()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext();
        var (context, _) = CreateAspNetCoreContext(httpContext);
        var request = (await context.GetHttpRequestDataAsync())!;

        await request.CreateResponse().Body.WriteAsync(new byte[] { 1 });

        httpContext.Response.HasStarted.Should().BeTrue("the first body write sends the headers");
        kestrel.Written.ToArray().Should().Equal(1);
    }

    [Fact]
    public async Task Invoke_WhenFunctionSetStatusAndHeaders_ClearsThemBeforeWritingTheError()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext();
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, CreateMemoryPackNegotiatingFactory());

        await middleware.Invoke(context, ctx => SetStatusAndHeadersThenThrow(ctx, new NotFoundException(ERROR_CODE, ERROR_MESSAGE)));

        invocationResult().Should().BeAssignableTo<HttpResponseData>()
            .Which.StatusCode.Should().Be(HttpStatusCode.NotFound);
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        httpContext.Response.Headers.Should().NotContainKey(SET_COOKIE, "no header the function set may survive");
        httpContext.Response.Headers.Should().NotContainKey(FUNCTION_HEADER);
        httpContext.Response.Headers.ContentType.ToString().Should().Be(SerializationFactory.JsonContentType);
        using var json = await ReadBodyAsync(kestrel);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
    }

    [Fact]
    public async Task Invoke_WhenFunctionWroteBodyBytes_LogsResponseStartedAndRethrowsOriginal()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext();
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, ctx => WriteBodyThenThrow(ctx, thrown));

        (await act.Should().ThrowAsync<NotFoundException>(
                "headers and body bytes are already on the wire, so only a failed invocation is honest"))
            .Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
        logger.VerifyLogged(LogLevel.Error, RESPONSE_ALREADY_STARTED_EVENT_ID);
        logger.VerifyNotLogged(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
        Encoding.UTF8.GetString(kestrel.Written.ToArray()).Should().Be("{\"partial\":", "nothing is appended to a started body");
    }

    [Fact]
    public async Task Invoke_WhenErrorWriteFailsMidBody_LogsWriteFailureThenResponseStartedAndRethrows()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext(KestrelLikeResponse.WriteFailure.MidBody);
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull("no fallback can follow a started body");
        logger.VerifyLogged(LogLevel.Error, ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
        logger.VerifyLogged(LogLevel.Error, RESPONSE_ALREADY_STARTED_EVENT_ID);
        logger.VerifyNotLogged(FALLBACK_RESPONSE_FAILED_EVENT_ID);
        kestrel.Writes.Should().Be(1, "the fallback body is never written");
    }

    [Fact]
    public async Task Invoke_WhenErrorWriteFailsBeforeTheResponseStarts_ClearsItsHeadersBeforeTheFallback()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext(KestrelLikeResponse.WriteFailure.BeforeStart);
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new RateLimitedException(TimeSpan.FromSeconds(30), storeUnavailable: false, RateLimitWindow.Minute);

        await middleware.Invoke(context, _ => throw thrown);

        invocationResult().Should().NotBeNull();
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        httpContext.Response.Headers.Should().NotContainKey(HttpHeaderNames.RetryAfter,
            "the failed 429's headers must not leak into the fallback 500");
        using var json = await ReadBodyAsync(kestrel);
        json.RootElement.GetProperty("code").GetString().Should().Be(MiddlewareErrorCodes.InternalError);
    }

    [Fact]
    public async Task Invoke_WhenAHeaderIsRefusedAfterTheResponseStarted_TreatsItAsAWriteFailure()
    {
        var (httpContext, kestrel) = KestrelLikeResponse.CreateHttpContext();
        var (context, invocationResult) = CreateAspNetCoreContext(httpContext);
        // The server starts the response as it refuses the header, as a concurrent flush would.
        var response = new HeaderRefusingResponseData(context)
        {
            OnRefusal = () => kestrel.StartAsync().GetAwaiter().GetResult()
        };
        var request = new Moq.Mock<HttpRequestData>(context);
        request.Setup(r => r.CreateResponse()).Returns(response);
        context.Features.Set<IHttpRequestDataFeature>(new TestHttpRequestDataFeature(request.Object));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, CreateMemoryPackNegotiatingFactory());
        var thrown = new RateLimitedException(TimeSpan.FromSeconds(30), storeUnavailable: true, RateLimitWindow.Minute);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<RateLimitedException>(
                "a refusal on a started response is not one dropped header"))
            .Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
        logger.VerifyNotLogged(ERROR_HEADER_DROPPED_EVENT_ID);
        logger.VerifyLogged(LogLevel.Error, ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
        logger.VerifyLogged(LogLevel.Error, RESPONSE_ALREADY_STARTED_EVENT_ID);
    }
}
