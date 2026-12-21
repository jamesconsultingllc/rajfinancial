using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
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
/// Runs <see cref="ExceptionMiddleware.Invoke"/> end to end with a throwing <c>next</c> delegate and
/// checks what the client receives: status, error code, body shape and headers. Error bodies are
/// JSON even when the request negotiated MemoryPack, because <see cref="ApiErrorResponse"/> has no
/// MemoryPack formatter. Also covers the paths where no response can be written: non-HTTP triggers,
/// a failing serializer, and a cancelled invocation.
/// </summary>
public class ExceptionMiddlewareResponseTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";
    private const string FUNCTION_NAME = "GetAssetById";
    private const string TRACE_PARENT = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private const int RETRY_AFTER_SECONDS = 30;

    /// <summary>A fake secret planted in exception messages; it must never reach a response body.</summary>
    private const string FAKE_SECRET = "FAKE-SECRET-7f3a9c";

    private const string CODE_PROPERTY = "code";
    private const string MESSAGE_PROPERTY = "message";
    private const string DETAILS_PROPERTY = "details";
    private const string TRACE_ID_PROPERTY = "traceId";

    private const int UNHANDLED_EXCEPTION_EVENT_ID = 5008;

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
    /// A logger mock with every level enabled, so the source-generated log methods reach
    /// <see cref="ILogger.Log{TState}"/> and can be verified.
    /// </summary>
    private static Mock<ILogger<ExceptionMiddleware>> CreateEnabledLogger()
    {
        var logger = new Mock<ILogger<ExceptionMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        return logger;
    }

    /// <summary>
    /// Builds a context as <see cref="ContentNegotiationMiddleware"/> would leave it for a request
    /// that negotiated MemoryPack. With <paramref name="isHttp"/> false the context has no HTTP
    /// request, as for a queue or timer trigger.
    /// </summary>
    private static (TestFunctionContext Context, Mock<HttpRequestData>? Request, Func<object?> InvocationResult)
        CreateContext(SerializationFactory factory, bool isHttp = true)
    {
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
        var request = isHttp ? context.CreateMockHttpRequest() : null;
        var invocationResult = context.RecordInvocationResult();

        return (context, request, invocationResult);
    }

    /// <summary>
    /// Invokes the middleware with a request that negotiated MemoryPack, and returns the response
    /// it published as the invocation result.
    /// </summary>
    private static async Task<HttpResponseData> InvokeWithMemoryPackNegotiatedAsync(System.Exception thrown)
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);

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

    private static string ReadBodyText(HttpResponseData response)
    {
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }

    /// <summary>Throws from a named frame, so a test can check the stack trace survived a rethrow.</summary>
    private static Task ThrowFromNonHttpHandler(System.Exception ex) => throw ex;

    [Fact]
    public async Task Invoke_WhenNextThrowsWithMemoryPackNegotiated_PublishesJsonError()
    {
        var response = await InvokeWithMemoryPackNegotiatedAsync(new NotFoundException(ERROR_CODE, ERROR_MESSAGE));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(ERROR_CODE);
        json.RootElement.GetProperty(MESSAGE_PROPERTY).GetString().Should().Be(ERROR_MESSAGE);
        json.RootElement.GetProperty(TRACE_ID_PROPERTY).GetString().Should().Be(TRACE_PARENT);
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
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(MiddlewareErrorCodes.RateLimited);
    }

    [Fact]
    public async Task Invoke_WhenRateLimitStoreUnavailable_Publishes503WithStoreUnavailableCodeAndRetryAfter()
    {
        var thrown = new RateLimitedException(
            TimeSpan.FromSeconds(RETRY_AFTER_SECONDS), storeUnavailable: true, RateLimitWindow.Minute);

        var response = await InvokeWithMemoryPackNegotiatedAsync(thrown);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.GetValues(HttpHeaderNames.RetryAfter)
            .Should().ContainSingle().Which.Should().Be(RETRY_AFTER_SECONDS.ToString(CultureInfo.InvariantCulture));
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString()
            .Should().Be(MiddlewareErrorCodes.RateLimitStoreUnavailable);
        json.RootElement.GetProperty(MESSAGE_PROPERTY).GetString().Should().NotBeNullOrWhiteSpace();
        json.RootElement.GetProperty(TRACE_ID_PROPERTY).GetString().Should().Be(TRACE_PARENT);
    }

    // =========================================================================
    // Every mapped exception type -> status code + error code + body shape
    // =========================================================================

    /// <summary>
    /// One row of the exception-to-response mapping. <see cref="FixedMessage"/> is the message the
    /// client must receive whatever the exception said; null means the exception's own message is
    /// client-facing by contract and is passed through.
    /// </summary>
    private sealed record MappingCase(
        Func<System.Exception> Create,
        HttpStatusCode Status,
        string Code,
        string? FixedMessage,
        bool HasDetails = false);

    private static readonly Dictionary<string, MappingCase> MappingCases = new()
    {
        ["NotFound"] = new(
            () => new NotFoundException(ERROR_CODE, ERROR_MESSAGE),
            HttpStatusCode.NotFound, ERROR_CODE, FixedMessage: null),
        ["Validation"] = new(
            () => new ValidationException("Name is required", new Dictionary<string, object>
            {
                ["name"] = new List<string> { "Name is required" }
            }),
            HttpStatusCode.BadRequest, MiddlewareErrorCodes.ValidationFailed, FixedMessage: null, HasDetails: true),
        ["Unauthorized"] = new(
            () => new UnauthorizedException($"User ID not found ({FAKE_SECRET})"),
            HttpStatusCode.Unauthorized, MiddlewareErrorCodes.AuthRequired, ClientErrorMessages.AuthRequired),
        ["Forbidden"] = new(
            () => new ForbiddenException($"Missing role Administrator ({FAKE_SECRET})"),
            HttpStatusCode.Forbidden, MiddlewareErrorCodes.AuthForbidden, ClientErrorMessages.AuthForbidden),
        ["Conflict"] = new(
            () => new ConflictException("ENTITY_SLUG_DUPLICATE", "Slug 'family-trust' is already in use."),
            HttpStatusCode.Conflict, "ENTITY_SLUG_DUPLICATE", FixedMessage: null),
        ["DbConcurrency"] = new(
            () => new DbUpdateConcurrencyException($"Database operation affected 0 rows ({FAKE_SECRET})"),
            HttpStatusCode.Conflict, MiddlewareErrorCodes.DbConcurrencyConflict, ClientErrorMessages.DbConcurrencyConflict),
        ["BusinessRule"] = new(
            () => new BusinessRuleException("ENTITY_PERSONAL_CANNOT_DELETE", "Personal entities cannot be deleted."),
            HttpStatusCode.UnprocessableEntity, "ENTITY_PERSONAL_CANNOT_DELETE", FixedMessage: null),
        ["RateLimited"] = new(
            () => new RateLimitedException(TimeSpan.FromSeconds(RETRY_AFTER_SECONDS), storeUnavailable: false, RateLimitWindow.Minute),
            HttpStatusCode.TooManyRequests, MiddlewareErrorCodes.RateLimited, FixedMessage: null),
        ["RateLimitStoreUnavailable"] = new(
            () => new RateLimitedException(TimeSpan.FromSeconds(RETRY_AFTER_SECONDS), storeUnavailable: true, RateLimitWindow.Minute),
            HttpStatusCode.ServiceUnavailable, MiddlewareErrorCodes.RateLimitStoreUnavailable, FixedMessage: null),
        ["Configuration"] = new(
            () => new ConfigurationException($"Missing setting; Server=tcp:db;Password={FAKE_SECRET}"),
            HttpStatusCode.InternalServerError, MiddlewareErrorCodes.ConfigurationError, ClientErrorMessages.ConfigurationError),
        ["Unhandled"] = new(
            () => new InvalidOperationException($"Connection failed: Password={FAKE_SECRET}"),
            HttpStatusCode.InternalServerError, MiddlewareErrorCodes.InternalError, ClientErrorMessages.InternalError),
    };

    public static TheoryData<string> MappingCaseNames() => new(MappingCases.Keys);

    [Theory]
    [MemberData(nameof(MappingCaseNames))]
    public async Task Invoke_WhenNextThrows_PublishesMappedStatusCodeAndBody(string caseName)
    {
        var mapping = MappingCases[caseName];
        var thrown = mapping.Create();

        var response = await InvokeWithMemoryPackNegotiatedAsync(thrown);

        response.StatusCode.Should().Be(mapping.Status);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        var root = json.RootElement;
        var expectedProperties = mapping.HasDetails
            ? new[] { CODE_PROPERTY, MESSAGE_PROPERTY, DETAILS_PROPERTY, TRACE_ID_PROPERTY }
            : [CODE_PROPERTY, MESSAGE_PROPERTY, TRACE_ID_PROPERTY];
        root.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(expectedProperties);

        root.GetProperty(CODE_PROPERTY).GetString().Should().Be(mapping.Code);
        root.GetProperty(MESSAGE_PROPERTY).GetString().Should().Be(mapping.FixedMessage ?? thrown.Message);
        root.GetProperty(TRACE_ID_PROPERTY).GetString().Should().Be(TRACE_PARENT);
        ReadBodyText(response).Should().NotContain(FAKE_SECRET);
    }

    // =========================================================================
    // 500 bodies never carry the exception's message or type
    // =========================================================================

    [Fact]
    public async Task Invoke_WhenUnhandledExceptionThrown_500BodyOmitsExceptionMessageAndType()
    {
        var inner = new TimeoutException($"inner detail {FAKE_SECRET}");
        var thrown = new InvalidOperationException($"Server=tcp:sql;Password={FAKE_SECRET}", inner);

        var response = await InvokeWithMemoryPackNegotiatedAsync(thrown);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = ReadBodyText(response);
        body.Should().NotContain(FAKE_SECRET);
        body.Should().NotContain(nameof(InvalidOperationException));
        body.Should().NotContain(nameof(TimeoutException));
        body.Should().NotContain("System.");
        body.Should().NotContain(" at ", "no stack frame may reach the client");
    }

    // =========================================================================
    // F1 - non-HTTP triggers must not report a failed invocation as success
    // =========================================================================

    public static TheoryData<string> NonHttpCaseNames() => new("NotFound", "Unhandled");

    [Theory]
    [MemberData(nameof(NonHttpCaseNames))]
    public async Task Invoke_WhenNonHttpInvocationThrows_RethrowsOriginalExceptionWithItsStack(string caseName)
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory, isHttp: false);
        var thrown = MappingCases[caseName].Create();
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, factory);

        var act = () => middleware.Invoke(context, _ => ThrowFromNonHttpHandler(thrown));

        var assertion = await act.Should().ThrowAsync<System.Exception>(
            "the host must see the failure so it can retry or poison the message");
        assertion.Which.Should().BeSameAs(thrown);
        assertion.Which.StackTrace.Should().Contain(nameof(ThrowFromNonHttpHandler),
            "the original stack trace must survive the rethrow");
        invocationResult().Should().BeNull("there is no HTTP response to publish");
    }

    [Fact]
    public async Task Invoke_WhenNonHttpInvocationThrows_StillLogsTheException()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, _) = CreateContext(factory, isHttp: false);
        var thrown = new InvalidOperationException("queue handler failed");
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        await act.Should().ThrowAsync<InvalidOperationException>();
        logger.Verify(l => l.Log(
                LogLevel.Error,
                It.Is<EventId>(e => e.Id == UNHANDLED_EXCEPTION_EVENT_ID),
                It.IsAny<It.IsAnyType>(),
                thrown,
                It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()),
            Times.Once);
    }

    // =========================================================================
    // F2 - fallback when building or writing the error response fails
    // =========================================================================

    [Fact]
    public async Task Invoke_WhenErrorSerializationFails_PublishesMinimalJson500()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);
        var failingFactory = new Mock<ISerializationFactory>();
        failingFactory
            .Setup(f => f.SerializeAsync(It.IsAny<ApiErrorResponse>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"serializer failed {FAKE_SECRET}"));
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, failingFactory.Object);
        var thrown = new NotFoundException(ERROR_CODE, $"Asset {FAKE_SECRET} was not found");

        await middleware.Invoke(context, _ => throw thrown);

        var response = invocationResult().Should().BeAssignableTo<HttpResponseData>(
            "a failed error write must still leave a response, never an empty success").Subject;
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Headers.GetValues(HttpHeaderNames.ContentType)
            .Should().ContainSingle().Which.Should().Be(SerializationFactory.JsonContentType);

        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(CODE_PROPERTY, MESSAGE_PROPERTY, TRACE_ID_PROPERTY);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(MiddlewareErrorCodes.InternalError);
        json.RootElement.GetProperty(MESSAGE_PROPERTY).GetString().Should().Be(ClientErrorMessages.InternalError);
        json.RootElement.GetProperty(TRACE_ID_PROPERTY).GetString().Should().Be(TRACE_PARENT);
        ReadBodyText(response).Should().NotContain(FAKE_SECRET);
    }

    [Fact]
    public async Task Invoke_WhenErrorSerializationFails_LogsTheWriteFailureWithOriginalExceptionType()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, _) = CreateContext(factory);
        var writeFailure = new InvalidOperationException("serializer failed");
        var failingFactory = new Mock<ISerializationFactory>();
        failingFactory
            .Setup(f => f.SerializeAsync(It.IsAny<ApiErrorResponse>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(writeFailure);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, failingFactory.Object);

        await middleware.Invoke(context, _ => throw new NotFoundException(ERROR_CODE, ERROR_MESSAGE));

        logger.Verify(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(nameof(NotFoundException))),
                writeFailure,
                It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task Invoke_WhenFallbackResponseAlsoFails_RethrowsOriginalException()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        request!.Setup(r => r.CreateResponse()).Throws(new InvalidOperationException("response unavailable"));
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, factory);
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<NotFoundException>(
                "if no response can be written the host must still fail the invocation (fail closed)"))
            .Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
    }

    // =========================================================================
    // F4 - only a cancelled invocation is rethrown as a cancellation
    // =========================================================================

    [Fact]
    public async Task Invoke_WhenOperationCanceledWithoutInvocationCancellation_PublishesGeneric500()
    {
        var thrown = new TaskCanceledException($"HttpClient.Timeout of 100 seconds elapsing {FAKE_SECRET}");

        var response = await InvokeWithMemoryPackNegotiatedAsync(thrown);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(MiddlewareErrorCodes.InternalError);
        json.RootElement.GetProperty(MESSAGE_PROPERTY).GetString().Should().Be(ClientErrorMessages.InternalError);
        ReadBodyText(response).Should().NotContain(FAKE_SECRET);
    }

    [Fact]
    public async Task Invoke_WhenInvocationCancelled_RethrowsCancellation()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        context.SetCancellationToken(cts.Token);
        var thrown = new OperationCanceledException(cts.Token);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, factory);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull("a client cancel gets no error body");
    }
}
