using System.Globalization;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Runs <see cref="ExceptionMiddleware.Invoke"/> end to end with MemoryPack negotiated and a
/// throwing <c>next</c> delegate: the published error response must be JSON, because
/// <see cref="ApiErrorResponse"/> has no MemoryPack formatter.
/// </summary>
public class ExceptionMiddlewareResponseTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string FUNCTION_NAME = "GetAssetById";
    private const string TRACE_PARENT = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private const int RETRY_AFTER_SECONDS = 30;

    private static SerializationFactory CreateMemoryPackNegotiatingFactory()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { ConfigurationKeys.AzureFunctionsEnvironment, Environments.Development },
                { ConfigurationKeys.SerializationPreferMemoryPackInDevelopment, "true" }
            })
            .Build();

        return new SerializationFactory(configuration, new Mock<ILogger<SerializationFactory>>().Object);
    }

    /// <summary>
    /// Invokes the middleware with a request that negotiated MemoryPack, as
    /// <see cref="ContentNegotiationMiddleware"/> would leave it, and returns the response it published.
    /// </summary>
    private static async Task<HttpResponseData> InvokeWithMemoryPackNegotiatedAsync(System.Exception thrown)
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var negotiated = factory.GetPreferredContentType(SerializationFactory.MemoryPackContentType);
        negotiated.Should().Be(SerializationFactory.MemoryPackContentType, "the request negotiated MemoryPack");

        var functionDefinition = new Mock<FunctionDefinition>();
        functionDefinition.SetupGet(d => d.Name).Returns(FUNCTION_NAME);
        var traceContext = new Mock<TraceContext>();
        traceContext.SetupGet(t => t.TraceParent).Returns(TRACE_PARENT);

        var context = new TestFunctionContext
        {
            FunctionDefinitionValue = functionDefinition.Object,
            TraceContextValue = traceContext.Object
        }.WithResponseContentType(negotiated);
        context.CreateMockHttpRequest();
        var invocationResult = context.RecordInvocationResult();

        var middleware = new ExceptionMiddleware(
            new Mock<ILogger<ExceptionMiddleware>>().Object, factory);

        await middleware.Invoke(context, _ => throw thrown);

        return invocationResult().Should().BeAssignableTo<HttpResponseData>(
            "the middleware publishes the error response as the invocation result").Subject;
    }

    private static async Task<JsonDocument> ReadJsonBodyAsync(HttpResponseData response)
    {
        response.Body.Position = 0;
        return await JsonDocument.ParseAsync(response.Body);
    }

    [Fact]
    public async Task Invoke_WhenNextThrowsWithMemoryPackNegotiated_PublishesJsonError()
    {
        var response = await InvokeWithMemoryPackNegotiatedAsync(new NotFoundException(ERROR_CODE, ERROR_MESSAGE));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
        json.RootElement.GetProperty("message").GetString().Should().Be(ERROR_MESSAGE);
        json.RootElement.GetProperty("traceId").GetString().Should().Be(TRACE_PARENT);
    }

    [Fact]
    public async Task Invoke_WhenRateLimitedWithMemoryPackNegotiated_PublishesJsonErrorWithRetryAfter()
    {
        var thrown = new RateLimitedException(
            TimeSpan.FromSeconds(RETRY_AFTER_SECONDS), storeUnavailable: false, RateLimitWindow.Minute);

        var response = await InvokeWithMemoryPackNegotiatedAsync(thrown);

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter)
            .Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS.ToString(CultureInfo.InvariantCulture));
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().NotBeNullOrEmpty();
    }
}
