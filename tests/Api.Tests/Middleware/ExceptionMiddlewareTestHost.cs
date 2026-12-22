using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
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

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Shared setup for the <see cref="ExceptionMiddleware"/> tests: a context as
/// <see cref="ContentNegotiationMiddleware"/> leaves it for a request that negotiated MemoryPack,
/// a logger whose source-generated calls can be verified, and helpers to read the published body.
/// </summary>
internal static class ExceptionMiddlewareTestHost
{
    public const string FUNCTION_NAME = "GetAssetById";
    public const string TRACE_PARENT = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    /// <summary>A fake secret planted in exception messages; it must never reach a response body.</summary>
    public const string FAKE_SECRET = "FAKE-SECRET-7f3a9c";

    // EventIds of ExceptionMiddleware's [LoggerMessage] methods.
    public const int UNHANDLED_EXCEPTION_EVENT_ID = 5008;
    public const int ERROR_RESPONSE_WRITE_FAILED_EVENT_ID = 5010;
    public const int FALLBACK_RESPONSE_FAILED_EVENT_ID = 5011;
    public const int ERROR_HEADER_DROPPED_EVENT_ID = 5012;
    public const int HTTP_REQUEST_UNAVAILABLE_EVENT_ID = 5013;
    public const int RESPONSE_ALREADY_STARTED_EVENT_ID = 5014;
    public const int INVOCATION_CANCELLED_EVENT_ID = 5015;
    public const int UNHANDLED_AFTER_CANCELLATION_EVENT_ID = 5016;

    /// <summary>The key the ASP.NET Core integration stores the <see cref="HttpContext"/> under.</summary>
    private const string HTTP_CONTEXT_ITEM_KEY = "HttpRequestContext";

    private const string ASP_NET_CORE_REQUEST_DATA_TYPE =
        "Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.AspNetCoreHttpRequestData";

    public static SerializationFactory CreateMemoryPackNegotiatingFactory()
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
    public static Mock<ILogger<ExceptionMiddleware>> CreateEnabledLogger()
    {
        var logger = new Mock<ILogger<ExceptionMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        return logger;
    }

    /// <summary>
    /// Builds a context for a request that negotiated MemoryPack. With <paramref name="isHttp"/>
    /// false the context has no HTTP request, as for a queue or timer trigger.
    /// </summary>
    public static (TestFunctionContext Context, Mock<HttpRequestData>? Request, Func<object?> InvocationResult)
        CreateContext(SerializationFactory factory, bool isHttp = true)
    {
        var negotiated = factory.GetPreferredContentType(SerializationFactory.MemoryPackContentType);
        negotiated.Should().Be(SerializationFactory.MemoryPackContentType, "the request negotiated MemoryPack");

        var context = CreateBareContext().WithResponseContentType(negotiated);
        var request = isHttp ? context.CreateMockHttpRequest() : null;
        var invocationResult = context.RecordInvocationResult();

        return (context, request, invocationResult);
    }

    /// <summary>
    /// Builds a context wired the way <c>ConfigureFunctionsWebApplication</c> wires it: the SDK's own
    /// ASP.NET Core request data over <paramref name="httpContext"/>, whose <c>CreateResponse()</c>
    /// wraps the single <see cref="HttpContext.Response"/>, and the context stored where
    /// <c>FunctionContext.GetHttpContext()</c> finds it.
    /// </summary>
    public static (TestFunctionContext Context, Func<object?> InvocationResult) CreateAspNetCoreContext(
        HttpContext httpContext)
    {
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("localhost");
        httpContext.Request.Path = "/api/assets";

        var context = CreateBareContext();
        context.Items[HTTP_CONTEXT_ITEM_KEY] = httpContext;
        var requestDataType = typeof(Microsoft.Azure.Functions.Worker.FunctionContextExtensions).Assembly
            .GetType(ASP_NET_CORE_REQUEST_DATA_TYPE, throwOnError: true)!;
        var requestData = (HttpRequestData)Activator.CreateInstance(
            requestDataType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            args: [httpContext.Request, context],
            culture: null)!;
        context.Features.Set<IHttpRequestDataFeature>(new TestHttpRequestDataFeature(requestData));

        return (context, context.RecordInvocationResult());
    }

    private static TestFunctionContext CreateBareContext()
    {
        var functionDefinition = new Mock<FunctionDefinition>();
        functionDefinition.SetupGet(d => d.Name).Returns(FUNCTION_NAME);
        var traceContext = new Mock<TraceContext>();
        traceContext.SetupGet(t => t.TraceParent).Returns(TRACE_PARENT);

        return new TestFunctionContext
        {
            FunctionDefinitionValue = functionDefinition.Object,
            TraceContextValue = traceContext.Object
        };
    }

    /// <summary>Verifies one log entry with <paramref name="eventId"/> at <paramref name="level"/>.</summary>
    public static void VerifyLogged(
        this Mock<ILogger<ExceptionMiddleware>> logger,
        LogLevel level,
        int eventId,
        System.Exception? exception = null,
        Times? times = null) =>
        logger.Verify(l => l.Log(
                level,
                It.Is<EventId>(e => e.Id == eventId),
                It.IsAny<It.IsAnyType>(),
                It.Is<System.Exception?>(e => exception == null || ReferenceEquals(e, exception)),
                It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()),
            times ?? Times.Once());

    /// <summary>Verifies nothing was logged with <paramref name="eventId"/>.</summary>
    public static void VerifyNotLogged(this Mock<ILogger<ExceptionMiddleware>> logger, int eventId) =>
        logger.Verify(l => l.Log(
                It.IsAny<LogLevel>(),
                It.Is<EventId>(e => e.Id == eventId),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<System.Exception?>(),
                It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()),
            Times.Never);

    /// <summary>The formatted text of each log entry with <paramref name="eventId"/>.</summary>
    public static IReadOnlyList<string> LoggedStatesFor(this Mock<ILogger<ExceptionMiddleware>> logger, int eventId) =>
        logger.Invocations
            .Where(i => i.Method.Name == nameof(ILogger.Log) && i.Arguments[1] is EventId e && e.Id == eventId)
            .Select(i => i.Arguments[2]?.ToString() ?? string.Empty)
            .ToList();

    public static async Task<JsonDocument> ReadJsonBodyAsync(HttpResponseData response)
    {
        response.Body.Position = 0;
        return await JsonDocument.ParseAsync(response.Body);
    }

    public static string ReadBodyText(HttpResponseData response)
    {
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }

    /// <summary>A response whose body writes part of what it is given, then fails.</summary>
    public static TestHttpResponseData CreateResponseFailingMidWrite(FunctionContext context) =>
        new(context, HttpStatusCode.OK) { Body = new FailingMidWriteStream() };
}

/// <summary>
/// Writes the first half of a buffer, then throws, like a connection dropped mid-body. It fails
/// the first <paramref name="failures"/> writes and lets later ones through.
/// </summary>
internal sealed class FailingMidWriteStream(int failures = int.MaxValue) : MemoryStream
{
    private int remainingFailures = failures;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (remainingFailures <= 0)
        {
            await base.WriteAsync(buffer, cancellationToken);
            return;
        }

        remainingFailures--;
        await base.WriteAsync(buffer[..(buffer.Length / 2)], cancellationToken);
        throw new IOException("connection reset while writing the body");
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
}

/// <summary>
/// A response that refuses every header after its Content-Type, as a server refuses a value it
/// cannot parse or a header set on a response that has started.
/// </summary>
internal sealed class HeaderRefusingResponseData(FunctionContext context) : HttpResponseData(context)
{
    private HttpHeadersCollection headers = new();

    public bool RefuseHeaders { get; set; } = true;

    /// <summary>Runs just before each refusal.</summary>
    public Action? OnRefusal { get; init; }

    public override HttpStatusCode StatusCode { get; set; }

    public override HttpHeadersCollection Headers
    {
        get
        {
            if (!RefuseHeaders || !headers.Contains(HttpHeaderNames.ContentType))
            {
                return headers;
            }

            OnRefusal?.Invoke();
            throw new InvalidOperationException("headers are read-only");
        }
        set => headers = value;
    }

    public override Stream Body { get; set; } = new MemoryStream();

    public override HttpCookies Cookies => throw new NotSupportedException();
}
