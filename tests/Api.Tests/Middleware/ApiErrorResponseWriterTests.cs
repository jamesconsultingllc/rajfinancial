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

    private const string RATE_LIMIT_HEADER = "X-RateLimit-Remaining";

    private static async Task<(HttpResponseData Response, List<HeaderRejection> Rejected)> CreateWithHeadersAsync(
        Dictionary<string, string> headers,
        HttpStatusCode statusCode = HttpStatusCode.TooManyRequests,
        HttpRequestData? request = null)
    {
        var (defaultRequest, factory) = CreateRequest();
        var rejected = new List<HeaderRejection>();
        var response = await ApiErrorResponseWriter.CreateResponseAsync(
            request ?? defaultRequest, statusCode, CreateError(), factory, headers, rejected.Add);
        return (response, rejected);
    }

    [Fact]
    public async Task CreateResponseAsync_AppliesAdditionalHeaders()
    {
        var (response, rejected) = await CreateWithHeadersAsync(new Dictionary<string, string>
        {
            { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS },
            { "RateLimit-Policy", "100;w=60" },
            { "x-ratelimit-limit", "100" },
        });

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter).Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS);
        response.Headers.GetValues("RateLimit-Policy").Should().ContainSingle().Which.Should().Be("100;w=60");
        response.Headers.GetValues("X-RateLimit-Limit").Should().ContainSingle().Which.Should().Be("100");
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);
        rejected.Should().BeEmpty();
    }

    public static TheoryData<string, string, string> InvalidHeaders() => new()
    {
        // CR/LF in the value would split the header and inject a new one (CWE-113).
        { RATE_LIMIT_HEADER, "ok\r\nSet-Cookie: session=injected", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "ok\nSet-Cookie: session=injected", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "ok\rSet-Cookie: session=injected", nameof(HeaderRejectionReason.InvalidValue) },
        // Other control characters are not valid field-value characters either.
        { RATE_LIMIT_HEADER, "null\0byte", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "delete\u007Fchar", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "next\u0085line", nameof(HeaderRejectionReason.InvalidValue) }, // C1 control (NEL)
        // Only visible ASCII, SP and HTAB are allowed: Kestrel rejects anything else, and a line
        // separator can still break log and proxy parsing.
        { RATE_LIMIT_HEADER, "caf\u00e9", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "line\u2028separator", nameof(HeaderRejectionReason.InvalidValue) },
        { RATE_LIMIT_HEADER, "emoji\U0001F600", nameof(HeaderRejectionReason.InvalidValue) },
        // Names must be RFC 9110 tokens.
        { "X-RateLimit-Detail\r\nSet-Cookie", "1", nameof(HeaderRejectionReason.InvalidName) },
        { "X RateLimit Detail", "1", nameof(HeaderRejectionReason.InvalidName) },
        { "X-RateLimit-Detail:", "1", nameof(HeaderRejectionReason.InvalidName) },
        { "", "1", nameof(HeaderRejectionReason.InvalidName) },
        { " ", "1", nameof(HeaderRejectionReason.InvalidName) },
        { "X-RateLimit-Caf\u00e9", "1", nameof(HeaderRejectionReason.InvalidName) },
        // Only rate-limit headers may be set from an error's extra headers: never framing,
        // session, redirect, CORS, caching or security headers.
        { "Content-Type", "text/html", nameof(HeaderRejectionReason.NotAllowed) },
        { "content-length", "0", nameof(HeaderRejectionReason.NotAllowed) },
        { "Transfer-Encoding", "chunked", nameof(HeaderRejectionReason.NotAllowed) },
        { "Content-Encoding", "gzip", nameof(HeaderRejectionReason.NotAllowed) },
        { "Set-Cookie", "session=injected", nameof(HeaderRejectionReason.NotAllowed) },
        { "Location", "https://attacker.example/injected", nameof(HeaderRejectionReason.NotAllowed) },
        { "Refresh", "0;url=https://attacker.example/", nameof(HeaderRejectionReason.NotAllowed) },
        { "Connection", "close", nameof(HeaderRejectionReason.NotAllowed) },
        { "Access-Control-Allow-Origin", "*", nameof(HeaderRejectionReason.NotAllowed) },
        { "Strict-Transport-Security", "max-age=0", nameof(HeaderRejectionReason.NotAllowed) },
        { "Content-Security-Policy", "default-src *", nameof(HeaderRejectionReason.NotAllowed) },
        { "X-Content-Type-Options", "none", nameof(HeaderRejectionReason.NotAllowed) },
        { "Cache-Control", "public, max-age=31536000", nameof(HeaderRejectionReason.NotAllowed) },
        { "X-Error-Detail", "1", nameof(HeaderRejectionReason.NotAllowed) },
        { "RateLimit", "1", nameof(HeaderRejectionReason.NotAllowed) },
        { "X-RateLimitX", "1", nameof(HeaderRejectionReason.NotAllowed) },
    };

    [Theory]
    [MemberData(nameof(InvalidHeaders))]
    public async Task CreateResponseAsync_WithInvalidAdditionalHeader_DropsItAndStillWritesError(
        string name, string value, string reason)
    {
        var (response, rejected) = await CreateWithHeadersAsync(new Dictionary<string, string>
        {
            { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS },
            { name, value }
        });

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter).Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS);
        response.Headers.Select(h => h.Key).Should().BeEquivalentTo(
            [HttpHeaderNames.ContentType, HttpHeaderNames.RetryAfter], "the invalid header must not be emitted");
        response.Headers.SelectMany(h => h.Value).Should().NotContain(v => v.Contains("injected"));
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);
        var rejection = rejected.Should().ContainSingle("the dropped header is reported so the caller can log it").Subject;
        rejection.Reason.ToString().Should().Be(reason);
        rejection.ExceptionType.Should().BeNull();

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
    }

    [Fact]
    public async Task CreateResponseAsync_WithInvalidHeaderName_ReportsPlaceholderNotTheName()
    {
        var (_, rejected) = await CreateWithHeadersAsync(
            new Dictionary<string, string> { { "X-RateLimit\r\nSet-Cookie: injected", "1" } });

        rejected.Should().Equal(new HeaderRejection(HttpHeaderValidator.InvalidNamePlaceholder, HeaderRejectionReason.InvalidName));
    }

    [Fact]
    public async Task CreateResponseAsync_WithHeaderThatIsNotAllowed_ReportsTheName()
    {
        var (_, rejected) = await CreateWithHeadersAsync(
            new Dictionary<string, string> { { "Set-Cookie", "session=injected" } });

        rejected.Should().Equal(new HeaderRejection("Set-Cookie", HeaderRejectionReason.NotAllowed));
    }

    [Fact]
    public async Task CreateResponseAsync_WhenTypedHeaderRejectsTheValue_DropsOnlyThatHeaderAndNamesTheExceptionType()
    {
        // "soon" is visible ASCII but not a valid Retry-After (delta-seconds or HTTP-date): the
        // typed header parser throws FormatException from Add.
        var (response, rejected) = await CreateWithHeadersAsync(
            new Dictionary<string, string>
            {
                { HttpHeaderNames.RetryAfter, "soon" },
                { RATE_LIMIT_HEADER, "kept" }
            },
            HttpStatusCode.ServiceUnavailable);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "one bad header must not turn a 503 into a 500");
        response.Headers.Contains(HttpHeaderNames.RetryAfter).Should().BeFalse();
        response.Headers.GetValues(RATE_LIMIT_HEADER).Should().ContainSingle().Which.Should().Be("kept");
        rejected.Should().Equal(
            new HeaderRejection(HttpHeaderNames.RetryAfter, HeaderRejectionReason.Refused, nameof(FormatException)));

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
    }

    [Fact]
    public async Task CreateResponseAsync_WithInvalidHeaderBeforeValidOnes_WritesEveryValidHeader()
    {
        var (response, rejected) = await CreateWithHeadersAsync(new Dictionary<string, string>
        {
            { RATE_LIMIT_HEADER, "bad\r\nSet-Cookie: injected" },
            { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS },
            { "X-RateLimit-Limit", "2" }
        });

        response.Headers.Select(h => h.Key).Should().BeEquivalentTo(
            HttpHeaderNames.ContentType, HttpHeaderNames.RetryAfter, "X-RateLimit-Limit");
        rejected.Should().Equal(new HeaderRejection(RATE_LIMIT_HEADER, HeaderRejectionReason.InvalidValue));
    }

    [Fact]
    public async Task CreateResponseAsync_WithTwoInvalidHeaders_ReportsBoth()
    {
        var (response, rejected) = await CreateWithHeadersAsync(new Dictionary<string, string>
        {
            { "X-RateLimit-First", "bad\nvalue" },
            { HttpHeaderNames.RetryAfter, RETRY_AFTER_SECONDS },
            { "X-Second", "value" }
        });

        response.Headers.Select(h => h.Key).Should().BeEquivalentTo(HttpHeaderNames.ContentType, HttpHeaderNames.RetryAfter);
        rejected.Should().Equal(
            new HeaderRejection("X-RateLimit-First", HeaderRejectionReason.InvalidValue),
            new HeaderRejection("X-Second", HeaderRejectionReason.NotAllowed));
    }

    [Fact]
    public async Task CreateResponseAsync_WithTabInHeaderValue_KeepsHeader()
    {
        var (response, rejected) = await CreateWithHeadersAsync(
            new Dictionary<string, string> { { RATE_LIMIT_HEADER, "a\tb" } });

        response.Headers.Contains(RATE_LIMIT_HEADER).Should().BeTrue("horizontal tab is allowed inside a field value");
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
