using System.Net;
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Functions;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Tests.Middleware;

namespace RajFinancial.Api.Tests.Functions;

/// <summary>
/// Tests for the seed-contact endpoint's error bodies: they never echo the request body or the
/// serializer's message. They set the process-wide seeding flag, so they run in their own
/// non-parallel collection.
/// </summary>
[Collection("TestingFunctionsEnv")]
public sealed class TestingFunctionsTests : IDisposable
{
    private const string SEEDING_FLAG = "ENABLE_CONTACT_TEST_SEEDING";
    private const string FAKE_SECRET = "FAKE-SECRET-7f3a9c";

    private readonly string? originalFlag = Environment.GetEnvironmentVariable(SEEDING_FLAG);
    private readonly TestingFunctions sut = new(
        new Mock<ILogger<TestingFunctions>>().Object, new SeedableContactResolver());

    public TestingFunctionsTests() => Environment.SetEnvironmentVariable(SEEDING_FLAG, "true");

    public void Dispose() => Environment.SetEnvironmentVariable(SEEDING_FLAG, originalFlag);

    private static async Task<(HttpStatusCode Status, string Body)> SeedAsync(TestingFunctions sut, string body)
    {
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = body;
        var request = context.CreateMockHttpRequest();

        var response = await sut.SeedContact(request.Object);

        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body, Encoding.UTF8, leaveOpen: true);
        return (response.StatusCode, await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task SeedContact_WithInvalidJson_Returns400WithoutEchoingTheBodyOrTheParserMessage()
    {
        var (status, body) = await SeedAsync(sut, $$"""{"contactId":"{{FAKE_SECRET}}""");

        status.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Be("Invalid JSON.");
    }

    [Fact]
    public async Task SeedContact_WithEmptyIds_Returns400WithoutEchoingTheBody()
    {
        var (status, body) = await SeedAsync(
            sut, $$"""{"contactId":"00000000-0000-0000-0000-000000000000","userId":"00000000-0000-0000-0000-000000000000","note":"{{FAKE_SECRET}}"}""");

        status.Should().Be(HttpStatusCode.BadRequest);
        body.Should().NotContain(FAKE_SECRET).And.NotContain("RawBody");
        body.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SeedContact_WithValidPayload_Returns204()
    {
        var (status, _) = await SeedAsync(
            sut, """{"contactId":"cccc0000-0000-0000-0000-000000000003","userId":"aaaa0000-0000-0000-0000-000000000001"}""");

        status.Should().Be(HttpStatusCode.NoContent);
    }
}

/// <summary>Serializes the tests that change the seeding environment flag.</summary>
[CollectionDefinition("TestingFunctionsEnv", DisableParallelization = true)]
public sealed class TestingFunctionsEnvCollection { }
