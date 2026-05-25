using System.Net;
using System.Net.Http;
using FluentAssertions;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Client.Core.Services.Auth;
using RajFinancial.Shared;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Client.Core.Tests.Services.Api;

/// <summary>
/// Unit tests for <see cref="MemoryPackApiClient"/>. Verify bearer-header injection,
/// the MemoryPack Accept media type, success deserialization, non-2xx → typed
/// <see cref="ApiClientException"/>, cancellation propagation, and the pre-flight
/// "no authenticated account" guard.
/// </summary>
public sealed class MemoryPackApiClientTests
{
    [Fact]
    public async Task GetMeAsync_Throws_When_Not_Authenticated_Without_Touching_Http()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = new FakeEntraAuthService { CurrentState = AuthState.SignedOut };
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.GetMeAsync();

        await act.Should().ThrowAsync<ApiClientException>()
            .Where(e => e.Message.Contains("signed in", StringComparison.OrdinalIgnoreCase)
                && e.StatusCode == HttpStatusCode.Unauthorized);
        handler.LastRequest.Should().BeNull("the client must short-circuit before touching HttpClient");
    }

    [Fact]
    public async Task GetMeAsync_Injects_Bearer_Token_And_Accept_Header()
    {
        var profile = NewProfile();
        var handler = new RecordingHandler(_ => MemoryPackResponse(HttpStatusCode.OK, profile));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = AuthenticatedFakeWithToken("test-jwt");
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var result = await sut.GetMeAsync();

        result.UserId.Should().Be(profile.UserId);
        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.Headers.Authorization.Should().NotBeNull();
        handler.LastRequest.Headers.Authorization!.Scheme.Should().Be("Bearer");
        handler.LastRequest.Headers.Authorization.Parameter.Should().Be("test-jwt");
        handler.LastRequest.Headers.Accept.Should().Contain(h => h.MediaType == ApiMediaTypes.MemoryPack);
        handler.LastRequest.RequestUri!.AbsolutePath.Should().Be("/api/auth/me");
    }

    [Fact]
    public async Task GetMeAsync_Deserializes_Successful_MemoryPack_Body()
    {
        var profile = NewProfile() with { Locale = "fr-FR", Currency = "EUR" };
        var handler = new RecordingHandler(_ => MemoryPackResponse(HttpStatusCode.OK, profile));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var result = await sut.GetMeAsync();

        result.Should().NotBeNull();
        result.Locale.Should().Be("fr-FR");
        result.Currency.Should().Be("EUR");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetMeAsync_Throws_ApiClientException_On_Non_Success(HttpStatusCode statusCode)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent("oops")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.GetMeAsync();

        var ex = await act.Should().ThrowAsync<ApiClientException>();
        ex.Which.StatusCode.Should().Be(statusCode);
        ex.Which.BodyExcerpt.Should().Be("oops");
    }

    [Fact]
    public async Task GetMeAsync_Propagates_Cancellation()
    {
        using var cts = new CancellationTokenSource();
        var handler = new RecordingHandler(async req =>
        {
            await cts.CancelAsync();
            req.GetHashCode(); // touch req so the compiler keeps the async lambda
            await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.GetMeAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GetMeAsync_Throws_When_Token_Acquisition_Fails()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = new FakeEntraAuthService
        {
            CurrentState = SignedInState,
            TokenFactory = _ => throw new InvalidOperationException("MSAL boom")
        };
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.GetMeAsync();

        var ex = await act.Should().ThrowAsync<ApiClientException>();
        ex.Which.InnerException.Should().BeOfType<InvalidOperationException>();
        handler.LastRequest.Should().BeNull("the client must not send a request when the token call fails");
    }

    [Fact]
    public async Task GetMeAsync_Falls_Back_To_Json_When_Server_Returns_Application_Json()
    {
        // The Functions host (SerializationFactory) forces JSON in Development
        // regardless of Accept — the client must honor the actual Content-Type.
        var profile = NewProfile() with { Locale = "de-DE", Currency = "EUR" };
        var handler = new RecordingHandler(_ => JsonResponse(HttpStatusCode.OK, profile));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var sut = new MemoryPackApiClient(httpClient, AuthenticatedFakeWithToken("tok"), NullLogger<MemoryPackApiClient>.Instance);

        var result = await sut.GetMeAsync();

        result.Locale.Should().Be("de-DE");
        result.Currency.Should().Be("EUR");
    }

    [Fact]
    public async Task GetMeAsync_Translates_InteractionRequired_To_Unauthorized_ApiClientException()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7071/") };
        var auth = new FakeEntraAuthService
        {
            CurrentState = SignedInState,
            TokenFactory = scope => throw new InteractionRequiredException(scope)
        };
        var sut = new MemoryPackApiClient(httpClient, auth, NullLogger<MemoryPackApiClient>.Instance);

        var act = () => sut.GetMeAsync();

        var ex = await act.Should().ThrowAsync<ApiClientException>();
        ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        ex.Which.InnerException.Should().BeOfType<InteractionRequiredException>();
        handler.LastRequest.Should().BeNull("the client must not send a request when silent token acquisition fails");
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static readonly AuthState SignedInState = new(
        IsAuthenticated: true,
        DisplayName: "Test User",
        Username: "test@example.com",
        ObjectId: "00000000-0000-0000-0000-000000000001");

    private static FakeEntraAuthService AuthenticatedFakeWithToken(string token)
        => new() { CurrentState = SignedInState, TokenFactory = _ => Task.FromResult(token) };

    private static UserProfileResponse NewProfile() => new()
    {
        UserId = "user-1",
        DisplayName = "Test User",
        Locale = "en-US",
        Timezone = "America/New_York",
        Currency = "USD",
        CreatedAt = new DtoDateTime(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc))
    };

    private static HttpResponseMessage MemoryPackResponse<T>(HttpStatusCode status, T payload)
    {
        var bytes = MemoryPackSerializer.Serialize(payload);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ApiMediaTypes.MemoryPack);
        return new HttpResponseMessage(status) { Content = content };
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode status, T payload)
    {
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ApiMediaTypes.Json);
        return new HttpResponseMessage(status) { Content = content };
    }

    private sealed class FakeEntraAuthService : IEntraAuthService
    {
        public required AuthState CurrentState { get; set; }
        public Func<string, Task<string>>? TokenFactory { get; set; }

        public AuthState Current => CurrentState;

#pragma warning disable CS0067 // event is unused in the test fake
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
