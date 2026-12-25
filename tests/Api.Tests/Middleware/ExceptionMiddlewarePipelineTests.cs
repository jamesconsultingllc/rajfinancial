using System.Diagnostics;
using System.Net;
using System.Net.Mime;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Net.Http.Headers;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>Checks the serialized error contract returned to the Functions worker.</summary>
public class ExceptionMiddlewarePipelineTests
{
    private const string INTERNAL_DIAGNOSTIC = "synthetic internal diagnostic";
    private const string INNER_DIAGNOSTIC = "inner diagnostic";
    private const string UNEXPECTED_FAILURE = "An unexpected error occurred";
    private const string CODE = "code";
    private const string MESSAGE = "message";
    private const string TRACE_ID = "traceId";
    private const string DETAILS = "details";
    private const string DB_CONCURRENCY_CONFLICT = "DB_CONCURRENCY_CONFLICT";
    private const string INTERNAL_ERROR = "INTERNAL_ERROR";
    private const string CONFIGURATION_ERROR = "CONFIGURATION_ERROR";
    private const string AUTH_REQUIRED = "AUTH_REQUIRED";
    private const string AUTH_FORBIDDEN = "AUTH_FORBIDDEN";
    private const string VALIDATION_FAILED = "VALIDATION_FAILED";
    private const string RATE_LIMITED = "RATE_LIMITED";
    private const string RATE_LIMIT_STORE_UNAVAILABLE = "RATE_LIMIT_STORE_UNAVAILABLE";

    [Fact]
    public Task Concurrent_update_returns_reload_instructions_without_EF_details() =>
        AssertResponseAsync(new DbUpdateConcurrencyException(INTERNAL_DIAGNOSTIC),
            HttpStatusCode.Conflict, DB_CONCURRENCY_CONFLICT,
            "The resource was modified concurrently. Please reload and retry.");

    [Fact]
    public Task Failed_database_update_hides_EF_and_inner_exception() =>
        AssertResponseAsync(new DbUpdateException(INTERNAL_DIAGNOSTIC, new Exception(INNER_DIAGNOSTIC)),
            HttpStatusCode.InternalServerError, INTERNAL_ERROR, UNEXPECTED_FAILURE);

    [Fact]
    public Task Unexpected_failure_hides_exception_and_inner_exception() =>
        AssertResponseAsync(new InvalidOperationException(INTERNAL_DIAGNOSTIC, new Exception(INNER_DIAGNOSTIC)),
            HttpStatusCode.InternalServerError, INTERNAL_ERROR, UNEXPECTED_FAILURE);

    [Fact]
    public Task Configuration_failure_hides_configuration_details() =>
        AssertResponseAsync(new ConfigurationException(INTERNAL_DIAGNOSTIC),
            HttpStatusCode.InternalServerError, CONFIGURATION_ERROR, "Service configuration error");

    [Fact]
    public Task Missing_authentication_returns_fixed_message() =>
        AssertResponseAsync(new UnauthorizedException(INTERNAL_DIAGNOSTIC),
            HttpStatusCode.Unauthorized, AUTH_REQUIRED, "Authentication is required.");

    [Fact]
    public Task Forbidden_request_returns_fixed_message() =>
        AssertResponseAsync(new ForbiddenException(INTERNAL_DIAGNOSTIC),
            HttpStatusCode.Forbidden, AUTH_FORBIDDEN, "You do not have permission to perform this action.");

    [Fact]
    public Task Missing_resource_preserves_domain_error()
    {
        const string ERROR = "ITEM_MISSING";
        const string REASON = "Item not found";
        return AssertResponseAsync(new NotFoundException(ERROR, REASON), HttpStatusCode.NotFound, ERROR, REASON);
    }

    [Fact]
    public Task Conflict_preserves_domain_error()
    {
        const string ERROR = "ITEM_EXISTS";
        const string REASON = "Duplicate item";
        return AssertResponseAsync(new ConflictException(ERROR, REASON), HttpStatusCode.Conflict, ERROR, REASON);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.PreconditionRequired)]
    [InlineData(false, HttpStatusCode.PreconditionFailed)]
    public Task Precondition_preserves_domain_error(bool isMissing, HttpStatusCode expected)
    {
        const string ERROR = "ITEM_VERSION";
        const string REASON = "Item version problem";
        return AssertResponseAsync(
            new PreconditionException(ERROR, REASON) { IsMissing = isMissing }, expected, ERROR, REASON);
    }

    [Fact]
    public Task Validation_failure_can_name_a_specific_code()
    {
        const string ERROR = "ITEM_VERSION_INVALID";
        const string REASON = "Invalid version";
        return AssertResponseAsync(
            new ValidationException(REASON) { ErrorCode = ERROR }, HttpStatusCode.BadRequest, ERROR, REASON);
    }

    [Fact]
    public Task Business_rule_preserves_domain_error()
    {
        const string ERROR = "ITEM_LOCKED";
        const string REASON = "Item locked";
        return AssertResponseAsync(new BusinessRuleException(ERROR, REASON),
            HttpStatusCode.UnprocessableEntity, ERROR, REASON);
    }

    [Fact]
    public async Task Validation_failure_after_MemoryPack_negotiation_preserves_field_errors_as_JSON()
    {
        const string REASON = "Invalid item";
        var errors = new Dictionary<string, object>
        {
            ["ItemName"] = new[] { "Required", "Too short" },
            ["Count"] = new[] { "Must be positive" }
        };

        var expected = JsonSerializer.SerializeToElement(errors);

        var body = await AssertResponseAsync(new ValidationException(REASON, errors),
            HttpStatusCode.BadRequest, VALIDATION_FAILED, REASON, hasDetails: true,
            negotiatedType: SerializationFactory.MemoryPackContentType);

        var details = body.GetProperty(DETAILS);
        JsonElement.DeepEquals(details, expected).Should().BeTrue("expected {0} but got {1}", expected, details);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Quota_exceeded_rounds_up_retry_after(bool seedHeaders) =>
        AssertResponseAsync(new RateLimitedException(TimeSpan.FromSeconds(1.5), false, RateLimitWindow.Minute),
            HttpStatusCode.TooManyRequests, RATE_LIMITED, "Minute rate-limit exceeded; retry after 2s.",
            retryAfter: "2", seedHeaders: seedHeaders);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Unavailable_store_returns_service_unavailable_with_minimum_retry_after(bool seedHeaders) =>
        AssertResponseAsync(new RateLimitedException(TimeSpan.Zero, true, RateLimitWindow.None),
            HttpStatusCode.ServiceUnavailable, RATE_LIMIT_STORE_UNAVAILABLE,
            "Rate-limit store unavailable; retry after 1s.", retryAfter: "1", seedHeaders: seedHeaders);

    private static TestFunctionContext CreateContext(IServiceProvider services, string traceParent, bool seedHeaders)
    {
        var trace = Mock.Of<TraceContext>(t => t.TraceParent == traceParent);
        var definition = Mock.Of<FunctionDefinition>(f => f.Name == "TestFunction");
        var context = new TestFunctionContext(trace, definition, services);
        var request = context.CreateMockHttpRequest();
        if (seedHeaders)
        {
            // A pre-populated response must not produce duplicate or stale headers.
            var initial = new TestHttpResponseData(context, HttpStatusCode.OK);
            initial.Headers.Add(HeaderNames.ContentType, MediaTypeNames.Text.Plain);
            initial.Headers.Add(HeaderNames.RetryAfter, "99");
            request.Setup(r => r.CreateResponse()).Returns(initial);
        }

        return context;
    }

    private static async Task<JsonElement> AssertResponseAsync(
        Exception exception, HttpStatusCode status, string code, string message,
        bool hasDetails = false, string? retryAfter = null, bool seedHeaders = false, string? negotiatedType = null)
    {
        using var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(TestHost.Named(Environments.Production))
            .AddSingleton<ILogger<SerializationFactory>>(NullLogger<SerializationFactory>.Instance)
            .AddSingleton<ISerializationFactory, SerializationFactory>()
            .AddSingleton<ILogger<ExceptionMiddleware>>(NullLogger<ExceptionMiddleware>.Instance)
            .AddSingleton<ExceptionMiddleware>()
            .BuildServiceProvider();
        var traceParent = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";
        var context = CreateContext(services, traceParent, seedHeaders);
        if (negotiatedType is not null)
            context.WithResponseContentType(negotiatedType);
        var middleware = context.InstanceServices.GetRequiredService<ExceptionMiddleware>();

        await middleware.Invoke(context, _ => Task.FromException(exception));

        var response = context.GetInvocationResult().Value.Should().BeAssignableTo<HttpResponseData>().Subject;
        response.StatusCode.Should().Be(status);
        string[] headers = retryAfter is null
            ? [HeaderNames.ContentType]
            : [HeaderNames.ContentType, HeaderNames.RetryAfter];
        response.Headers.Select(header => header.Key).Should().BeEquivalentTo(headers);
        response.Headers.GetValues(HeaderNames.ContentType).Should().Equal(MediaTypeNames.Application.Json);
        if (retryAfter is not null)
            response.Headers.GetValues(HeaderNames.RetryAfter).Should().Equal(retryAfter);

        using var stream = response.Body;
        stream.Position = 0;
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(stream);
        string[] fields = hasDetails ? [CODE, MESSAGE, TRACE_ID, DETAILS] : [CODE, MESSAGE, TRACE_ID];
        body.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(fields);
        body.GetProperty(CODE).GetString().Should().Be(code);
        body.GetProperty(MESSAGE).GetString().Should().Be(message);
        body.GetProperty(TRACE_ID).GetString().Should().Be(traceParent);
        return body;
    }
}
