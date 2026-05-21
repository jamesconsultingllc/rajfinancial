// ============================================================================
// RAJ Financial - Multimodal AI Ask Integration Step Definitions (AB#688)
// ============================================================================
// Reqnroll step definitions for AiAskMultimodal.feature integration tests.
// Covers boundary validation: auth/role gates, MIME allow-list, size and
// count limits, malformed multipart bodies. Happy-path routing is exercised
// by unit tests under tests/Api.Tests/Services/Ai/Ask/ to avoid coupling
// integration runs to a live LLM.
// ============================================================================

using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using RajFinancial.IntegrationTests.Support;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Step definitions for the multimodal AI Ask endpoint
///     (<c>POST /api/ai/ask/multimodal</c>).
/// </summary>
[Binding]
[Scope(Tag = "ai")]
public class AiAskMultimodalSteps
{
    private const string MultimodalAskPath = "/api/ai/ask/multimodal";

    private readonly FunctionsHostFixture fixture;
    private readonly TestAuthHelper authHelper;
    private readonly HttpClient client;

    private HttpResponseMessage? response;
    private string? responseBody;
    private string? authToken;

    public AiAskMultimodalSteps(FunctionsHostFixture fixture, TestAuthHelper authHelper)
    {
        this.fixture = fixture;
        this.authHelper = authHelper;
        client = fixture.Client;
    }

    // =========================================================================
    // Given
    // =========================================================================

    [Given("the API is running")]
    public async Task GivenTheApiIsRunning()
    {
        await fixture.EnsureHostIsRunningAsync();
    }

    [Given("I am not authenticated")]
    public void GivenIAmNotAuthenticated()
    {
        authToken = null;
    }

    [Given(@"I am authenticated as user ""(.*)"" with role ""(.*)""")]
    public async Task GivenIAmAuthenticatedAsUserWithRole(string email, string role)
    {
        authToken = await authHelper.GetTokenForRoleAsync(email, role);
    }

    // =========================================================================
    // When — multipart variants
    // =========================================================================

    [When(@"I send a multimodal Ask request with question ""(.*)"" and no attachments")]
    public async Task WhenISendAMultimodalAskWithQuestionAndNoAttachments(string question)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(question), "question");
        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with question ""(.*)"" and an attachment of type ""(.*)"" with (\d+) bytes")]
    public async Task WhenISendAMultimodalAskWithSingleAttachment(string question, string mediaType, int bytes)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(question), "question");
        content.Add(BuildBinaryPart(new byte[bytes], mediaType), "attachment", "test.bin");
        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with question ""(.*)"" and (\d+) small ""(.*)"" attachments")]
    public async Task WhenISendAMultimodalAskWithManySmallAttachments(string question, int count, string mediaType)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(question), "question");
        for (var i = 0; i < count; i++)
        {
            content.Add(
                BuildBinaryPart(new byte[64], mediaType),
                "attachment",
                $"a{i}.bin");
        }

        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with no question and no attachments")]
    public async Task WhenISendAMultimodalAskWithNoQuestionAndNoAttachments()
    {
        var content = new MultipartFormDataContent();
        await SendMultimodalAsync(content);
    }

    // =========================================================================
    // When — non-multipart probe
    // =========================================================================

    [When(@"I send a JSON POST to ""(.*)"" with body ""(.*)""")]
    public async Task WhenISendAJsonPostToWithBody(string path, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        SetAuthHeader(request);
        response = await client.SendAsync(request);
        responseBody = await response.Content.ReadAsStringAsync();
    }

    // =========================================================================
    // Then
    // =========================================================================

    [Then(@"the response status should be (.*)")]
    public void ThenTheResponseStatusShouldBe(int expectedStatus)
    {
        response.Should().NotBeNull();
        ((int)response!.StatusCode).Should().Be(expectedStatus,
            $"expected HTTP {expectedStatus} but got {(int)response.StatusCode}. Body: {TruncateBody()}");
    }

    [Then(@"the error code should be ""(.*)""")]
    public void ThenTheErrorCodeShouldBe(string expectedCode)
    {
        responseBody.Should().NotBeNullOrEmpty();
        responseBody.Should().Contain(expectedCode);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static ByteArrayContent BuildBinaryPart(byte[] payload, string mediaType)
    {
        // Content-Disposition (name + fileName) is set by callers via
        // MultipartFormDataContent.Add(content, name, fileName); explicitly
        // assigning it here would just be overwritten on Add(). We only set
        // Content-Type — that's the one header MultipartFormDataContent.Add
        // does not touch.
        var part = new ByteArrayContent(payload);
        part.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
        return part;
    }

    private async Task SendMultimodalAsync(HttpContent content)
    {
        // Ownership note: HttpRequestMessage.Dispose() disposes its Content, so
        // we deliberately do NOT wrap callers' MultipartFormDataContent in an
        // outer `using` — that would double-dispose. The `using` on the request
        // below is the single owner.
        using var request = new HttpRequestMessage(HttpMethod.Post, MultimodalAskPath)
        {
            Content = content
        };
        SetAuthHeader(request);
        response = await client.SendAsync(request);
        responseBody = await response.Content.ReadAsStringAsync();
    }

    private void SetAuthHeader(HttpRequestMessage request)
    {
        if (!string.IsNullOrEmpty(authToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);
        }
    }

    private string TruncateBody()
    {
        const int max = 500;
        if (string.IsNullOrEmpty(responseBody)) return "<empty>";
        return responseBody.Length <= max ? responseBody : responseBody[..max] + "...";
    }
}
