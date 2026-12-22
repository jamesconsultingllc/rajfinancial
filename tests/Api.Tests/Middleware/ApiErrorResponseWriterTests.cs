using System.Net;
using System.Text.Json;
using FluentAssertions;
using MemoryPack;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Tests for <see cref="ApiErrorResponseWriter"/>: error responses are JSON even from a
/// factory that negotiates MemoryPack, because <see cref="ApiErrorResponse"/> has no MemoryPack
/// formatter. <see cref="ExceptionMiddlewareResponseTests"/> covers the middleware's use of it.
/// </summary>
public class ApiErrorResponseWriterTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string RETRY_AFTER_SECONDS = "30";

    /// <summary>
    /// A real factory set up so negotiation picks MemoryPack: Development with the opt-in on.
    /// </summary>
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

    private static ApiErrorResponse CreateError(Dictionary<string, object>? details = null) => new()
    {
        Code = ERROR_CODE,
        Message = ERROR_MESSAGE,
        Details = details,
        TraceId = "00-trace-span-01"
    };

    private static (HttpRequestData Request, SerializationFactory Factory) CreateRequest()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        factory.GetPreferredContentType(SerializationFactory.MemoryPackContentType)
            .Should().Be(SerializationFactory.MemoryPackContentType, "the factory negotiates MemoryPack");
        return (new TestFunctionContext().CreateMockHttpRequest().Object, factory);
    }

    private static async Task<JsonDocument> ReadJsonBodyAsync(HttpResponseData response)
    {
        response.Body.Position = 0;
        return await JsonDocument.ParseAsync(response.Body);
    }

    [Fact]
    public async Task CreateResponseAsync_FromMemoryPackNegotiatingFactory_WritesJsonError()
    {
        var (request, factory) = CreateRequest();

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request,
            HttpStatusCode.NotFound,
            CreateError(new Dictionary<string, object> { { "id", "not-a-guid" } }),
            factory);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
        json.RootElement.GetProperty("message").GetString().Should().Be(ERROR_MESSAGE);
        json.RootElement.GetProperty("details").GetProperty("id").GetString().Should().Be("not-a-guid");
    }

    [Fact]
    public async Task CreateResponseAsync_WithoutDetails_OmitsDetails()
    {
        var (request, factory) = CreateRequest();

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request, HttpStatusCode.BadRequest, CreateError(), factory);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
        json.RootElement.TryGetProperty("details", out _).Should().BeFalse();
    }

    [Fact]
    public async Task CreateResponseAsync_AppliesAdditionalHeaders()
    {
        var (request, factory) = CreateRequest();

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request,
            HttpStatusCode.TooManyRequests,
            CreateError(),
            factory,
            new Dictionary<string, string> { { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS } });

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter).Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);
    }

    [Fact]
    public async Task MemoryPackSerializationOfApiErrorResponse_Throws()
    {
        // Documents why error bodies can't follow MemoryPack negotiation: the type has no
        // MemoryPack formatter, so serializing it would throw out of the exception handler.
        var factory = CreateMemoryPackNegotiatingFactory();

        var act = () => factory.SerializeAsync(CreateError(), SerializationFactory.MemoryPackContentType);

        await act.Should().ThrowAsync<MemoryPackSerializationException>();
    }
}
