// ============================================================================
// RAJ Financial - Multimodal AI Ask Integration Step Definitions (AB#688)
// ============================================================================
// Reqnroll step definitions for AiAskMultimodal.feature integration tests.
// Covers boundary validation: auth/role gates, MIME allow-list, size and
// count limits, malformed multipart bodies, and the default-off attachment
// gate (AB#1137). The text-only success scenario is local only.
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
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
    private const string QuestionField = "question";
    private const string AttachmentField = "attachment";
    private const string StubPortSetting = "RAJFIN_ASK_STUB_PORT";
    private const string StubRejectionsHeader = "X-Ask-Stub-Rejections";
    private const string OmittedHeader = "omitted";
    private const string StubAnswer = "A plan for income and spending.";
    private const string MarkedQuestion = "Describe the sample file.";
    private const string MarkedFileName = "sample-marker.bin";
    private const string MarkedContent = "synthetic-file-marker";

    private readonly FunctionsHostFixture fixture;
    private readonly TestAuthHelper authHelper;
    private readonly HttpClient client;

    private HttpResponseMessage? response;
    private string? responseBody;
    private string? authToken;
    private string? accept = MediaTypeNames.Application.Json;
    private long? initialStubRejections;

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

    [Given("multimodal Ask is running with the local chat stub")]
    public async Task GivenMultimodalAskUsesLocalStub()
    {
        client.BaseAddress.Should().Be(new Uri("https://localhost:7071"),
            "the text-only scenario requires the HTTPS Functions host started by ask-chat-stub.cjs");
        initialStubRejections = await ReadStubRejectionsAsync();
    }

    private async Task<long> ReadStubRejectionsAsync()
    {
        ushort.TryParse(fixture.Configuration[StubPortSetting], out var port).Should().BeTrue(
            "start the Functions host with ask-chat-stub.cjs and set {0} in this terminal", StubPortSetting);
        using var probe = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        using var ready = await probe.GetAsync($"http://127.0.0.1:{port}/ask-stub/ready");
        ready.StatusCode.Should().Be(HttpStatusCode.NoContent);
        long.TryParse(ready.Headers.GetValues(StubRejectionsHeader).Single(), out var count).Should().BeTrue();
        return count;
    }

    [Given(@"the multimodal Ask Accept header is ""(.*)""")]
    public void GivenTheAcceptHeaderIs(string value) => accept = value == OmittedHeader ? null : value;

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
        content.Add(new StringContent(question), QuestionField);
        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with question ""(.*)"" and an attachment of type ""(.*)"" with (\d+) bytes")]
    public async Task WhenISendAMultimodalAskWithSingleAttachment(string question, string mediaType, int bytes)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(question), QuestionField);
        content.Add(BuildBinaryPart(new byte[bytes], mediaType), AttachmentField, "test.bin");
        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with a marked ""(.*)"" attachment")]
    public async Task WhenISendAMarkedAttachment(string mediaType)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(MarkedQuestion), QuestionField);
        content.Add(BuildBinaryPart(Encoding.UTF8.GetBytes(MarkedContent), mediaType), AttachmentField, MarkedFileName);
        await SendMultimodalAsync(content);
    }

    [When("I send a malformed attachment header")]
    public async Task WhenISendAMalformedAttachmentHeader()
    {
        const string boundary = "synthetic-boundary-marker";
        var content = new StringContent(
            $"--{boundary}\r\nContent-Disposition: form-data; name=\"{AttachmentField}\"\r\n" +
            $"{MarkedFileName}\r\n\r\n{MarkedContent}\r\n--{boundary}--\r\n");
        content.Headers.ContentType = MediaTypeHeaderValue.Parse($"{MediaTypeNames.Multipart.FormData}; boundary={boundary}");
        await SendMultimodalAsync(content);
    }

    [When("I send a multimodal Ask question with invalid UTF-8")]
    public async Task WhenISendInvalidQuestionBytes()
    {
        var content = new MultipartFormDataContent();
        byte[] bytes = [.. Encoding.UTF8.GetBytes(MarkedQuestion), 0xC3];
        content.Add(BuildBinaryPart(bytes, MediaTypeNames.Text.Plain), QuestionField);
        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with question ""(.*)"" and (\d+) small ""(.*)"" attachments")]
    public async Task WhenISendAMultimodalAskWithManySmallAttachments(string question, int count, string mediaType)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(question), QuestionField);
        for (var i = 0; i < count; i++)
        {
            content.Add(
                BuildBinaryPart(new byte[64], mediaType),
                AttachmentField,
                $"a{i}.bin");
        }

        await SendMultimodalAsync(content);
    }

    [When(@"I send a multimodal Ask request with no question and no attachments")]
    public async Task WhenISendAMultimodalAskWithNoQuestionAndNoAttachments()
    {
        var content = new ByteArrayContent([]);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse($"{MediaTypeNames.Multipart.FormData}; boundary=empty-test");
        await SendMultimodalAsync(content);
    }

    // =========================================================================
    // When — non-multipart probe
    // =========================================================================

    [When(@"I send a JSON POST to ""(.*)"" with body ""(.*)""")]
    public async Task WhenISendAJsonPostToWithBody(string path, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Content = new StringContent(body, Encoding.UTF8, MediaTypeNames.Application.Json);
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
        using var json = JsonDocument.Parse(responseBody!);
        json.RootElement.GetProperty("code").GetString().Should().Be(expectedCode);
    }

    [Then("the refusal contains no question, file name or attachment data")]
    public void ThenTheRefusalContainsNoRequestData()
    {
        (response!.Content.Headers.ContentType?.MediaType).Should().Be(MediaTypeNames.Application.Json);
        using var json = JsonDocument.Parse(responseBody!);
        json.RootElement.GetProperty("message").GetString().Should().NotBeNullOrWhiteSpace();
        responseBody.Should().NotContain(MarkedQuestion).And.NotContain(MarkedFileName)
            .And.NotContain(MarkedContent).And.NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(MarkedContent)));
    }

    [Then("the local chat stub rejected the text-only fixture")]
    public async Task ThenTheStubRejectedTheFixture()
    {
        initialStubRejections.Should().NotBeNull();
        (await ReadStubRejectionsAsync()).Should().BeGreaterThan(initialStubRejections!.Value);
    }

    [Then(@"the multimodal answer addresses ""(.*)""")]
    public void ThenTheMultimodalAnswerAddresses(string question)
    {
        (response!.Content.Headers.ContentType?.MediaType).Should().Be(MediaTypeNames.Application.Json);
        using var json = JsonDocument.Parse(responseBody!);
        var result = json.RootElement;
        result.GetProperty(QuestionField).GetString().Should().Be(question);
        result.GetProperty("answer").GetString().Should().Be(StubAnswer);
        result.GetProperty("citations").GetArrayLength().Should().Be(0);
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
        if (accept is not null)
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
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
