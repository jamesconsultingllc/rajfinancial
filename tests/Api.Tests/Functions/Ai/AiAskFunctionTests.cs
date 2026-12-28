// ============================================================================
// RAJ Financial — AI Ask Function Tests (B2 PR-A3.5)
// ============================================================================
// Security-first unit tests for AiAskFunction.
// Covers OWASP A01:2025 (Broken Access Control):
//   - 401 Unauthenticated
//   - 403 Wrong role (CRITICAL — IDOR-class)
//   - 200 Advisor success
//   - 200 Administrator success
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using FluentValidation;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Api.Validators;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Functions.Ai;

/// <summary>
/// Security-first unit tests for <see cref="AiAskFunction"/>. Closes ADO #654
/// (AC1) and #661 (AC8). Enforces OWASP A01 access control invariants.
/// </summary>
public class AiAskFunctionTests
{
    private readonly Mock<ILogger<AiAskFunction>> loggerMock;
    private readonly Mock<IAiAskService> askServiceMock;

    private static readonly Guid TestUserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public AiAskFunctionTests()
    {
        loggerMock = new Mock<ILogger<AiAskFunction>>();
        askServiceMock = new Mock<IAiAskService>();
    }

    private AiAskFunction CreateFunction()
        => new(loggerMock.Object, askServiceMock.Object);

    private static (HttpRequestData Request, TestFunctionContext Context) CreateAuthenticatedRequest(
        Guid userId,
        IReadOnlyList<string> roles,
        string requestBody)
    {
        var context = new TestFunctionContext
        {
            Items =
            {
                [FunctionContextKeys.IsAuthenticated] = true,
                [FunctionContextKeys.UserId] = userId.ToString(),
                [FunctionContextKeys.UserIdGuid] = userId,
                [FunctionContextKeys.UserEmail] = "user@rajfinancial.com",
                [FunctionContextKeys.UserName] = "Test User",
                [FunctionContextKeys.UserRoles] = roles,
                [FunctionContextKeys.RequestBody] = requestBody,
            },
        };

        context.WithServices(configure =>
        {
            configure.AddScoped<IValidator<AiAskRequest>, AiAskRequestValidator>();
        });

        var mockRequest = new Mock<HttpRequestData>(context);
        mockRequest.SetupGet(r => r.Url).Returns(new Uri("https://localhost/api/ai/ask"));
        mockRequest.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection());
        mockRequest.SetupGet(r => r.Body)
            .Returns(new MemoryStream(Encoding.UTF8.GetBytes(requestBody)));
        mockRequest.Setup(r => r.CreateResponse())
            .Returns(() =>
            {
                var mockResponse = new Mock<HttpResponseData>(context);
                mockResponse.SetupProperty(r => r.StatusCode);
                mockResponse.SetupProperty(r => r.Body, new MemoryStream());
                mockResponse.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection());
                return mockResponse.Object;
            });

        return (mockRequest.Object, context);
    }

    private static (HttpRequestData Request, TestFunctionContext Context) CreateUnauthenticatedRequest()
    {
        var context = new TestFunctionContext();
        var mockRequest = new Mock<HttpRequestData>(context);
        mockRequest.SetupGet(r => r.Url).Returns(new Uri("https://localhost/api/ai/ask"));
        mockRequest.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection());
        mockRequest.Setup(r => r.CreateResponse())
            .Returns(() =>
            {
                var mockResponse = new Mock<HttpResponseData>(context);
                mockResponse.SetupProperty(r => r.StatusCode);
                mockResponse.SetupProperty(r => r.Body, new MemoryStream());
                mockResponse.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection());
                return mockResponse.Object;
            });

        return (mockRequest.Object, context);
    }

    private static async Task<string> ReadResponseBody(HttpResponseData response)
    {
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static string SerializeRequest(string question)
        => JsonSerializer.Serialize(new AiAskRequest { Question = question }, JsonOptions);

    private static AiAnsweredQuestion CreateValidAnswer() => new()
    {
        Answer = "Your balance is 100 USD.",
        Question = "What is my balance?",
        Citations =
        [
            new AiCitation
            {
                SourceId = "acct-1",
                SourceLabel = "Checking",
                Value = 100m,
                CurrencyCode = "USD",
            },
        ],
    };

    // =========================================================================
    // 401 Unauthenticated
    // =========================================================================

    [Fact]
    public async Task Ask_Unauthenticated_Returns401()
    {
        var function = CreateFunction();
        var (request, context) = CreateUnauthenticatedRequest();

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Ask_Unauthenticated_ReturnsAuthRequiredCode()
    {
        var function = CreateFunction();
        var (request, context) = CreateUnauthenticatedRequest();

        var response = await function.Ask(request, context);

        var body = await ReadResponseBody(response);
        body.Should().Contain("AUTH_REQUIRED");
    }

    [Fact]
    public async Task Ask_Unauthenticated_DoesNotInvokeService()
    {
        var function = CreateFunction();
        var (request, context) = CreateUnauthenticatedRequest();

        await function.Ask(request, context);

        askServiceMock.Verify(
            s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // =========================================================================
    // 403 Forbidden — OWASP A01 IDOR-class (CRITICAL)
    // =========================================================================

    [Fact]
    public async Task Ask_ClientRole_Returns403()
    {
        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Client"],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Ask_ClientRole_ReturnsAuthForbiddenCode()
    {
        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Client"],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        var body = await ReadResponseBody(response);
        body.Should().Contain("AUTH_FORBIDDEN");
    }

    [Fact]
    public async Task Ask_ClientRole_DoesNotInvokeService()
    {
        // CRITICAL — proves wrong-role short-circuits BEFORE the AI service runs.
        // Without this guard, an authenticated Client could exfiltrate model
        // output and burn provider tokens.
        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Client"],
            requestBody: SerializeRequest("What is my balance?"));

        await function.Ask(request, context);

        askServiceMock.Verify(
            s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Ask_NoRoles_Returns403()
    {
        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: [],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // =========================================================================
    // 200 Success — Advisor
    // =========================================================================

    [Fact]
    public async Task Ask_AdvisorRole_Returns200()
    {
        var answer = CreateValidAnswer();
        askServiceMock
            .Setup(s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(answer);

        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Advisor"],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ask_AdvisorRole_ReturnsAnswerJson()
    {
        var answer = CreateValidAnswer();
        askServiceMock
            .Setup(s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(answer);

        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Advisor"],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        var body = await ReadResponseBody(response);
        body.Should().Contain("Your balance is 100 USD.");
        body.Should().Contain("acct-1");
    }

    [Fact]
    public async Task Ask_AdvisorRole_PassesQuestionToService()
    {
        AiAskRequest? capturedRequest = null;
        askServiceMock
            .Setup(s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AiAskRequest, CancellationToken>((r, _) => capturedRequest = r)
            .ReturnsAsync(CreateValidAnswer());

        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Advisor"],
            requestBody: SerializeRequest("What is my net worth?"));

        await function.Ask(request, context);

        capturedRequest.Should().NotBeNull();
        capturedRequest!.Question.Should().Be("What is my net worth?");
    }

    // =========================================================================
    // 200 Success — Administrator
    // =========================================================================

    [Fact]
    public async Task Ask_AdministratorRole_Returns200()
    {
        var answer = CreateValidAnswer();
        askServiceMock
            .Setup(s => s.AskAsync(It.IsAny<AiAskRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(answer);

        var function = CreateFunction();
        var (request, context) = CreateAuthenticatedRequest(
            TestUserId,
            roles: ["Administrator"],
            requestBody: SerializeRequest("What is my balance?"));

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
