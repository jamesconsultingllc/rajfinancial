using System.Globalization;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.RateLimit;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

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
    private const int RETRY_AFTER_SECONDS = 30;
    private const int NOT_FOUND_EVENT_ID = 5001;

    private const string CODE_PROPERTY = "code";
    private const string MESSAGE_PROPERTY = "message";
    private const string DETAILS_PROPERTY = "details";
    private const string TRACE_ID_PROPERTY = "traceId";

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

    /// <summary>Throws from a named frame, so a test can check the stack trace survived a rethrow.</summary>
    private static Task ThrowFromHandler(System.Exception ex) => throw ex;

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

    private const string DETAILS_FIELD = "name";
    private const string DETAILS_MESSAGE = "Name is required";


    private static readonly Dictionary<string, MappingCase> MappingCases = new()
    {
        ["NotFound"] = new(
            () => new NotFoundException(ERROR_CODE, ERROR_MESSAGE),
            HttpStatusCode.NotFound, ERROR_CODE, FixedMessage: null),
        ["Validation"] = new(
            () => new ValidationException(DETAILS_MESSAGE, new Dictionary<string, object>
            {
                [DETAILS_FIELD] = new List<string> { DETAILS_MESSAGE }
            }),
            HttpStatusCode.BadRequest, MiddlewareErrorCodes.ValidationFailed, FixedMessage: null, HasDetails: true),
        // An inner exception (framework, driver) may carry anything; it must never reach the body.
        ["ValidationWithSecretInner"] = new(
            () => new ValidationException(
                DETAILS_MESSAGE,
                new Dictionary<string, object> { [DETAILS_FIELD] = new List<string> { DETAILS_MESSAGE } },
                new JsonException($"'{FAKE_SECRET}' is invalid after a value. Path: $.name")),
            HttpStatusCode.BadRequest, MiddlewareErrorCodes.ValidationFailed, FixedMessage: null, HasDetails: true),
        ["UnauthorizedWithSecretInner"] = new(
            () => new UnauthorizedException(
                "Token validation failed",
                new InvalidOperationException($"IDX10223: lifetime validation failed; token {FAKE_SECRET}")),
            HttpStatusCode.Unauthorized, MiddlewareErrorCodes.AuthRequired, ClientErrorMessages.AuthRequired),
        ["ForbiddenWithSecretInner"] = new(
            () => new ForbiddenException(
                "Role check failed",
                new InvalidOperationException($"Role store query failed: Password={FAKE_SECRET}")),
            HttpStatusCode.Forbidden, MiddlewareErrorCodes.AuthForbidden, ClientErrorMessages.AuthForbidden),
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
        // Its message names the tool and a reason code; the client is told neither.
        ["CallerOwnedScope"] = new(
            () => AiSafetyInvariantViolationException.ForCallerOwnedRejection("Tool 'probe_tool' rejected: probe_reason."),
            HttpStatusCode.UnprocessableEntity, AiSafetyErrorCodes.EntityScopeViolation, AiSafetyClientMessages.EntityScopeViolation),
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
        if (mapping.HasDetails)
        {
            root.GetProperty(DETAILS_PROPERTY).GetProperty(DETAILS_FIELD).EnumerateArray()
                .Select(e => e.GetString()).Should().Equal(DETAILS_MESSAGE);
        }

        ReadBodyText(response).Should().NotContain(FAKE_SECRET);
    }

    [Fact]
    public async Task Invoke_WhenExceptionMessageCarriesLineBreaks_LogsItOnOneBoundedLine()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, _) = CreateContext(factory);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);
        var message = "Asset 'x\r\n2026-01-01 Forged: entry' was not found." + new string('x', 1000);

        await middleware.Invoke(context, _ => throw new NotFoundException(ERROR_CODE, message));

        var logged = logger.LoggedStatesFor(NOT_FOUND_EVENT_ID).Should().ContainSingle().Subject;
        logged.Should().NotContain("\r").And.NotContain("\n");
        logged.Length.Should().BeLessThan(message.Length, "the logged message is capped");
    }

    [Fact]
    public async Task Invoke_WhenTheResponseRefusesAHeader_DropsItLogsItAndKeepsTheStatus()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        var response = new HeaderRefusingResponseData(context);
        request!.Setup(r => r.CreateResponse()).Returns(response);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);
        var thrown = new RateLimitedException(
            TimeSpan.FromSeconds(RETRY_AFTER_SECONDS), storeUnavailable: true, RateLimitWindow.Minute);

        await middleware.Invoke(context, _ => throw thrown);

        response.RefuseHeaders = false;
        invocationResult().Should().BeSameAs(response);
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "a header the response refuses must not turn the 503 into the fallback 500");
        response.Headers.Contains(HttpHeaderNames.RetryAfter).Should().BeFalse();
        logger.VerifyLogged(LogLevel.Warning, ERROR_HEADER_DROPPED_EVENT_ID);
        logger.LoggedStatesFor(ERROR_HEADER_DROPPED_EVENT_ID).Should().ContainSingle().Which.Should().Be(
            $"Dropped header {HttpHeaderNames.RetryAfter} from an error response: Refused {nameof(InvalidOperationException)}");
        logger.VerifyNotLogged(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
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

        var act = () => middleware.Invoke(context, _ => ThrowFromHandler(thrown));

        var assertion = await act.Should().ThrowAsync<System.Exception>(
            "the host must see the failure so it can retry or poison the message");
        assertion.Which.Should().BeSameAs(thrown);
        assertion.Which.StackTrace.Should().Contain(nameof(ThrowFromHandler),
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
        logger.VerifyLogged(LogLevel.Error, UNHANDLED_EXCEPTION_EVENT_ID, thrown);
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

        logger.VerifyLogged(LogLevel.Error, ERROR_RESPONSE_WRITE_FAILED_EVENT_ID, writeFailure);
        logger.LoggedStatesFor(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID)
            .Should().ContainSingle().Which.Should().Contain(nameof(NotFoundException));
    }

    [Fact]
    public async Task Invoke_WhenErrorSerializationFails_WriteFailureLogOmitsTheOriginalMessage()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, _) = CreateContext(factory);
        var failingFactory = new Mock<ISerializationFactory>();
        failingFactory
            .Setup(f => f.SerializeAsync(It.IsAny<ApiErrorResponse>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("serializer failed"));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, failingFactory.Object);

        await middleware.Invoke(context, _ => throw new NotFoundException(ERROR_CODE, $"Asset {FAKE_SECRET}"));

        logger.LoggedStatesFor(ERROR_RESPONSE_WRITE_FAILED_EVENT_ID)
            .Should().ContainSingle().Which.Should().NotContain(FAKE_SECRET,
                "the write-failure entry names the original exception's type only");
    }

    [Fact]
    public async Task Invoke_WhenBodyWriteFailsMidway_PublishesFallbackOnAFreshResponse()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        var broken = CreateResponseFailingMidWrite(context);
        var fresh = new TestHttpResponseData(context, HttpStatusCode.OK);
        request!.SetupSequence(r => r.CreateResponse()).Returns(broken).Returns(fresh);
        var middleware = new ExceptionMiddleware(CreateEnabledLogger().Object, factory);

        await middleware.Invoke(context, _ => throw new NotFoundException(ERROR_CODE, ERROR_MESSAGE));

        invocationResult().Should().BeSameAs(fresh, "the half-written response is abandoned");
        fresh.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        using var json = await ReadJsonBodyAsync(fresh);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(MiddlewareErrorCodes.InternalError);
    }

    [Fact]
    public async Task Invoke_WhenFallbackBodyWriteAlsoFails_RethrowsOriginalAndPublishesNothing()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        request!.Setup(r => r.CreateResponse()).Returns(() => CreateResponseFailingMidWrite(context));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
        logger.VerifyLogged(LogLevel.Error, FALLBACK_RESPONSE_FAILED_EVENT_ID);
    }

    [Fact]
    public async Task Invoke_WhenFallbackResponseAlsoFails_RethrowsOriginalException()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        request!.Setup(r => r.CreateResponse()).Throws(new InvalidOperationException("response unavailable"));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => ThrowFromHandler(thrown));

        var assertion = await act.Should().ThrowAsync<NotFoundException>(
            "if no response can be written the host must still fail the invocation (fail closed)");
        assertion.Which.Should().BeSameAs(thrown);
        assertion.Which.StackTrace.Should().Contain(nameof(ThrowFromHandler),
            "the original stack trace must survive the rethrow");
        invocationResult().Should().BeNull();
        logger.VerifyLogged(LogLevel.Error, ERROR_RESPONSE_WRITE_FAILED_EVENT_ID);
        logger.VerifyLogged(LogLevel.Error, FALLBACK_RESPONSE_FAILED_EVENT_ID);
    }

    [Fact]
    public async Task Invoke_WhenReadingTheHttpRequestThrows_LogsItAndRethrowsOriginal()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);
        var requestFailure = new InvalidOperationException("binding data unavailable");
        context.Features.Set<IHttpRequestDataFeature>(new ThrowingHttpRequestDataFeature(requestFailure));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);
        var thrown = new NotFoundException(ERROR_CODE, ERROR_MESSAGE);

        var act = () => middleware.Invoke(context, _ => throw thrown);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Should().BeSameAs(thrown);
        invocationResult().Should().BeNull();
        logger.VerifyLogged(LogLevel.Error, HTTP_REQUEST_UNAVAILABLE_EVENT_ID, requestFailure);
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

    [Fact]
    public async Task Invoke_WhenInvocationCancelled_LogsAtDebugAndNotAsAnError()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, _) = CreateContext(factory);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        context.SetCancellationToken(cts.Token);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);

        var act = () => middleware.Invoke(context, _ => throw new OperationCanceledException(cts.Token));

        await act.Should().ThrowAsync<OperationCanceledException>();
        logger.VerifyLogged(LogLevel.Debug, INVOCATION_CANCELLED_EVENT_ID);
        logger.VerifyNotLogged(UNHANDLED_EXCEPTION_EVENT_ID);
    }

    /// <summary>
    /// Edges of the cancellation rule: only an <see cref="OperationCanceledException"/> raised while
    /// the invocation's own token is cancelled is rethrown; everything else gets the generic 500.
    /// </summary>
    private sealed record CancellationCase(
        bool InvocationCancelled,
        Func<CancellationToken, System.Exception> Create,
        LogLevel ExpectedLevel,
        int ExpectedEventId);

    private static readonly Dictionary<string, CancellationCase> CancellationCases = new()
    {
        // The client went away and the function failed some other way: still a 500, but logged lower.
        ["NonCancellationWithInvocationCancelled"] = new(
            InvocationCancelled: true,
            _ => new IOException("client disconnected"),
            LogLevel.Warning, UNHANDLED_AFTER_CANCELLATION_EVENT_ID),
        // An HttpClient timeout or an internal token: cancelled, but not the invocation.
        ["CancellationOfAnotherToken"] = new(
            InvocationCancelled: false,
            _ => new TaskCanceledException("timeout", null, new CancellationToken(canceled: true)),
            LogLevel.Error, UNHANDLED_EXCEPTION_EVENT_ID),
        ["CancellationInsideAggregate"] = new(
            InvocationCancelled: false,
            _ => new AggregateException(new OperationCanceledException()),
            LogLevel.Error, UNHANDLED_EXCEPTION_EVENT_ID),
        ["CancellationAsInnerException"] = new(
            InvocationCancelled: false,
            _ => new InvalidOperationException("wrapped", new OperationCanceledException()),
            LogLevel.Error, UNHANDLED_EXCEPTION_EVENT_ID),
        ["CancellationInsideAggregateWithInvocationCancelled"] = new(
            InvocationCancelled: true,
            token => new AggregateException(new OperationCanceledException(token)),
            LogLevel.Warning, UNHANDLED_AFTER_CANCELLATION_EVENT_ID),
    };

    public static TheoryData<string> CancellationCaseNames() => new(CancellationCases.Keys);

    [Theory]
    [MemberData(nameof(CancellationCaseNames))]
    public async Task Invoke_WhenNotACancellationOfTheInvocation_PublishesGeneric500(string caseName)
    {
        var testCase = CancellationCases[caseName];
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, _, invocationResult) = CreateContext(factory);
        using var cts = new CancellationTokenSource();
        if (testCase.InvocationCancelled)
        {
            await cts.CancelAsync();
        }

        context.SetCancellationToken(cts.Token);
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);

        await middleware.Invoke(context, _ => throw testCase.Create(cts.Token));

        var response = invocationResult().Should().BeAssignableTo<HttpResponseData>().Subject;
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        using var json = await ReadJsonBodyAsync(response);
        json.RootElement.GetProperty(CODE_PROPERTY).GetString().Should().Be(MiddlewareErrorCodes.InternalError);
        logger.VerifyLogged(testCase.ExpectedLevel, testCase.ExpectedEventId);
    }

    [Fact]
    public async Task Invoke_WhenTheTokenIsCancelledWhileTheExceptionIsHandled_ClassifiesItOnce()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var (context, request, invocationResult) = CreateContext(factory);
        using var cts = new CancellationTokenSource();
        context.SetCancellationToken(cts.Token);
        // The client goes away after the middleware caught the exception, as it reads the request.
        context.Features.Set<IHttpRequestDataFeature>(new CancellingHttpRequestDataFeature(request!.Object, cts));
        var logger = CreateEnabledLogger();
        var middleware = new ExceptionMiddleware(logger.Object, factory);

        await middleware.Invoke(context, _ => throw new InvalidOperationException("failed"));

        invocationResult().Should().BeAssignableTo<HttpResponseData>()
            .Which.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        logger.VerifyLogged(LogLevel.Error, UNHANDLED_EXCEPTION_EVENT_ID);
        logger.VerifyNotLogged(UNHANDLED_AFTER_CANCELLATION_EVENT_ID);
    }

    /// <summary>A request-data feature that cancels the invocation as it returns the request.</summary>
    private sealed class CancellingHttpRequestDataFeature(HttpRequestData request, CancellationTokenSource cts)
        : IHttpRequestDataFeature
    {
        public ValueTask<HttpRequestData?> GetHttpRequestDataAsync(FunctionContext context)
        {
            cts.Cancel();
            return ValueTask.FromResult<HttpRequestData?>(request);
        }
    }

    /// <summary>A request-data feature that fails, as a broken binding would.</summary>
    private sealed class ThrowingHttpRequestDataFeature(System.Exception failure) : IHttpRequestDataFeature
    {
        public ValueTask<HttpRequestData?> GetHttpRequestDataAsync(FunctionContext context) =>
            ValueTask.FromException<HttpRequestData?>(failure);
    }
}
