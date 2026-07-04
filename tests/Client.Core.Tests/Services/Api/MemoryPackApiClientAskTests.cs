using System.Net;
using System.Net.Http;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Client.Core.Services.Auth;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Client.Core.Tests.Services.Api;

/// <summary>
/// Unit tests for <see cref="IApiClient.AskAsync(AiAskRequest, CancellationToken)"/>.
/// Covers happy-path JSON round-trip, bearer/Content-Type wiring, every status code
/// the AI ask endpoint produces (400/401/403/422/429/5xx), the unauthenticated short
/// circuit, cancellation propagation, and the null-request guard.
/// </summary>
/// <remarks>
/// Uses the same <c>RecordingHandler</c> + <c>FakeEntraAuthService</c> patterns as
/// <see cref="MemoryPackApiClientTests"/>, but isolates the ask-specific assertions
/// here to keep each file focused on one verb.
/// </remarks>
public sealed class MemoryPackApiClientAskTests
{
    [Fact]
    public async Task AskAsync_Throws_When_Request_Is_Null()
    {
        using var httpClient = new HttpClient(new RecordingHandler()) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFake(), NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.AskAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task AskAsync_Throws_When_Not_Authenticated_Without_Touching_Http()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = new FakeEntraAuthService { CurrentState = AuthState.SignedOut };
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.AskAsync(new AiAskRequest { Question = "What is compound interest?" });

        await act.Should().ThrowAsync<ApiClientException>()
            .Where(e => e.Message.Contains("signed in", StringComparison.OrdinalIgnoreCase));
        handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task AskAsync_Posts_Json_With_Bearer_And_Accept_Headers()
    {
        var answer = SampleAnswer();
        var handler = new RecordingHandler(_ => JsonResponse(HttpStatusCode.OK, answer));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("test-jwt"), NullLogger<MemoryPackApiClient>.Instance);

        var result = await sut.AskAsync(new AiAskRequest { Question = "What is my net worth?" });

        result.Should().NotBeNull();
        result.Answer.Should().Be(answer.Answer);
        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.Method.Should().Be(HttpMethod.Post);
        handler.LastRequest.RequestUri!.AbsolutePath.Should().Be("/api/ai/ask");
        handler.LastRequest.Headers.Authorization!.Scheme.Should().Be("Bearer");
        handler.LastRequest.Headers.Authorization.Parameter.Should().Be("test-jwt");
        handler.LastRequest.Headers.Accept.Should().Contain(h => h.MediaType == ApiMediaTypes.Json);
        handler.LastRequest.Content.Should().NotBeNull();
        handler.LastRequest.Content!.Headers.ContentType!.MediaType.Should().Be(ApiMediaTypes.Json);
    }

    [Fact]
    public async Task AskAsync_Serializes_Request_Body_As_Json()
    {
        var answer = SampleAnswer();
        string? capturedBody = null;
        var handler = new RecordingHandler(async req =>
        {
            capturedBody = req.Content is null
                ? null
                : await req.Content.ReadAsStringAsync().ConfigureAwait(false);
            return JsonResponse(HttpStatusCode.OK, answer);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        await sut.AskAsync(new AiAskRequest { Question = "Hello there." });

        capturedBody.Should().NotBeNullOrEmpty();
        using var doc = JsonDocument.Parse(capturedBody!);
        doc.RootElement.GetProperty("question").GetString().Should().Be("Hello there.");
    }

    [Fact]
    public async Task AskAsync_Deserializes_Successful_AnsweredQuestion()
    {
        var answer = SampleAnswer() with
        {
            Citations =
            [
                new AiCitation
                {
                    SourceId = "acct-1",
                    SourceLabel = "Vanguard 401k",
                    Value = 42300.00m,
                    CurrencyCode = "USD"
                }
            ]
        };
        var handler = new RecordingHandler(_ => JsonResponse(HttpStatusCode.OK, answer));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var result = await sut.AskAsync(new AiAskRequest { Question = "What's in my 401k?" });

        result.Citations.Should().HaveCount(1);
        result.Citations[0].SourceLabel.Should().Be("Vanguard 401k");
        result.Citations[0].Value.Should().Be(42300.00m);
        result.Citations[0].CurrencyCode.Should().Be("USD");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AskAsync_Throws_ApiClientException_With_StatusCode_On_Non_Success(HttpStatusCode statusCode)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent("server says no")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.AskAsync(new AiAskRequest { Question = "any" });

        var ex = await act.Should().ThrowAsync<ApiClientException>();
        ex.Which.StatusCode.Should().Be(statusCode);
        ex.Which.BodyExcerpt.Should().Be("server says no");
    }

    [Fact]
    public async Task AskAsync_Translates_InteractionRequired_To_Unauthorized()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = new FakeEntraAuthService
        {
            CurrentState = SignedInState,
            TokenFactory = scope => throw new InteractionRequiredException(scope)
        };
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.AskAsync(new AiAskRequest { Question = "any" });

        var ex = await act.Should().ThrowAsync<ApiClientException>();
        ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        ex.Which.InnerException.Should().BeOfType<InteractionRequiredException>();
        handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task AskAsync_Propagates_Cancellation()
    {
        using var cts = new CancellationTokenSource();
        var handler = new RecordingHandler(async req =>
        {
            await cts.CancelAsync();
            req.GetHashCode();
            await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.AskAsync(new AiAskRequest { Question = "any" }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ------------------------------------------------------------------
    // Helpers (kept duplicated from MemoryPackApiClientTests to keep each
    // ask-vs-me test file self-contained; extracting to a shared helper file
    // is a separate cleanup if more verb tests land).
    // ------------------------------------------------------------------

    private static readonly AuthState SignedInState = new(
        IsAuthenticated: true,
        DisplayName: "Test User",
        Username: "test@example.com",
        ObjectId: "00000000-0000-0000-0000-000000000001");

    private static FakeEntraAuthService AuthenticatedFake()
        => new() { CurrentState = SignedInState, TokenFactory = _ => Task.FromResult("default-token") };

    private static FakeEntraAuthService AuthenticatedFakeWithToken(string token)
        => new() { CurrentState = SignedInState, TokenFactory = _ => Task.FromResult(token) };

    private static AiAnsweredQuestion SampleAnswer() => new()
    {
        Answer = "Compound interest is interest on interest.",
        Question = "What is compound interest?",
        Citations = []
    };

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode status, T payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ApiMediaTypes.Json);
        return new HttpResponseMessage(status) { Content = content };
    }

    private sealed class FakeEntraAuthService : IEntraAuthService
    {
        public required AuthState CurrentState { get; set; }
        public Func<string, Task<string>>? TokenFactory { get; set; }

        public AuthState Current => CurrentState;

#pragma warning disable CS0067
        public event EventHandler<AuthState>? AuthStateChanged;
#pragma warning restore CS0067

        public Task<AuthState> TryRestoreAsync(CancellationToken cancellationToken = default) => Task.FromResult(CurrentState);
        public Task<AuthState> SignInAsync(CancellationToken cancellationToken = default) => Task.FromResult(CurrentState);
        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> GetAccessTokenAsync(string scope, bool allowInteraction = false, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return TokenFactory is null ? Task.FromResult("default-token") : TokenFactory(scope);
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>>? responder;

        public RecordingHandler() { }
        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            => this.responder = req => Task.FromResult(responder(req));
        public RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
            => this.responder = responder;

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (responder is null)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            return await responder(request).ConfigureAwait(false);
        }
    }
}
