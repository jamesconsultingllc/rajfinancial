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

    public static TheoryData<string, string> InvalidHeaders() => new()
    {
        // CR/LF in the value would split the header and inject a new one (CWE-113).
        { "X-Error-Detail", "ok\r\nSet-Cookie: session=injected" },
        { "X-Error-Detail", "ok\nSet-Cookie: session=injected" },
        { "X-Error-Detail", "ok\rSet-Cookie: session=injected" },
        // Other control characters are not valid field-value characters either.
        { "X-Error-Detail", "null\0byte" },
        { "X-Error-Detail", "delete\u007Fchar" },
        // Names must be RFC 9110 tokens.
        { "X-Error-Detail\r\nSet-Cookie", "1" },
        { "X Error Detail", "1" },
        { "X-Error-Detail:", "1" },
        { "", "1" },
    };

    [Theory]
    [MemberData(nameof(InvalidHeaders))]
    public async Task CreateResponseAsync_WithInvalidAdditionalHeader_DropsItAndStillWritesError(string name, string value)
    {
        var (request, factory) = CreateRequest();
        var rejected = new List<string>();

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request,
            HttpStatusCode.TooManyRequests,
            CreateError(),
            factory,
            new Dictionary<string, string>
            {
                { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS },
                { name, value }
            },
            onHeaderRejected: rejected.Add);

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter).Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS);
        response.Headers.Select(h => h.Key).Should().BeEquivalentTo(
            [HttpHeaderNames.ContentType, HttpHeaderNames.RetryAfter], "the invalid header must not be emitted");
        response.Headers.SelectMany(h => h.Value).Should().NotContain(v => v.Contains("injected"));
        rejected.Should().ContainSingle("the dropped header is reported so the caller can log it");

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
    }

    [Fact]
    public async Task CreateResponseAsync_WithTabInHeaderValue_KeepsHeader()
    {
        var (request, factory) = CreateRequest();
        var rejected = new List<string>();

        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request,
            HttpStatusCode.TooManyRequests,
            CreateError(),
            factory,
            new Dictionary<string, string> { { "X-Error-Detail", "a\tb" } },
            onHeaderRejected: rejected.Add);

        response.Headers.Contains("X-Error-Detail").Should().BeTrue("horizontal tab is allowed inside a field value");
        rejected.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateFallbackResponseAsync_WritesMinimalJson500()
    {
        var (request, _) = CreateRequest();
        const string traceId = "00-trace-\"quoted\"-01";

        var response = await ApiErrorResponseWriter.CreateFallbackResponseAsync(request, traceId);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("code", "message", "traceId");
        json.RootElement.GetProperty("code").GetString().Should().Be(MiddlewareErrorCodes.InternalError);
        json.RootElement.GetProperty("message").GetString().Should().Be(ClientErrorMessages.InternalError);
        json.RootElement.GetProperty("traceId").GetString().Should().Be(traceId, "the trace id is JSON-encoded, not spliced in");
    }

    [Fact]
    public async Task CreateFallbackResponseAsync_WithoutTraceId_OmitsTraceId()
    {
        var (request, _) = CreateRequest();

        var response = await ApiErrorResponseWriter.CreateFallbackResponseAsync(request, traceId: null);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(MiddlewareErrorCodes.InternalError);
        json.RootElement.TryGetProperty("traceId", out _).Should().BeFalse("null members are omitted, as in every error body");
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
