using System.Net;
using System.Text.Json;
using FluentAssertions;
using MemoryPack;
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
/// Regression tests for error responses: they stay JSON even when the request negotiated
/// MemoryPack, because <see cref="ApiErrorResponse"/> has no MemoryPack formatter.
/// </summary>
public class ApiErrorResponseWriterTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string RETRY_AFTER = "Retry-After";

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

    /// <summary>
    /// Builds a request in a context whose negotiated response type is MemoryPack, as
    /// <see cref="ContentNegotiationMiddleware"/> would leave it.
    /// </summary>
    private static (TestFunctionContext Context, SerializationFactory Factory) CreateMemoryPackRequestContext()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.ResponseContentType] =
            factory.GetPreferredContentType(SerializationFactory.MemoryPackContentType);
        context.Items[FunctionContextKeys.ResponseContentType]
            .Should().Be(SerializationFactory.MemoryPackContentType, "the request negotiated MemoryPack");
        return (context, factory);
    }

    private static async Task<JsonDocument> ReadJsonBodyAsync(Microsoft.Azure.Functions.Worker.Http.HttpResponseData response)
    {
        response.Body.Position = 0;
        return await JsonDocument.ParseAsync(response.Body);
    }

    [Fact]
    public async Task CreateResponseAsync_WhenRequestNegotiatedMemoryPack_WritesJsonError()
    {
        var (context, factory) = CreateMemoryPackRequestContext();
        var request = context.CreateMockHttpRequest().Object;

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
        var (context, factory) = CreateMemoryPackRequestContext();
        var request = context.CreateMockHttpRequest().Object;

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request, HttpStatusCode.BadRequest, CreateError(), factory);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
        json.RootElement.TryGetProperty("details", out _).Should().BeFalse();
    }

    [Fact]
    public async Task CreateResponseAsync_AppliesAdditionalHeaders()
    {
        var (context, factory) = CreateMemoryPackRequestContext();
        var request = context.CreateMockHttpRequest().Object;

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request,
            HttpStatusCode.TooManyRequests,
            CreateError(),
            factory,
            new Dictionary<string, string> { { RETRY_AFTER, "30" } });

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(RETRY_AFTER).Should().ContainSingle().Which.Should().Be("30");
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
