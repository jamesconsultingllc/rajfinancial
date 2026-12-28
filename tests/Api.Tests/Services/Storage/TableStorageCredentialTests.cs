using System.ClientModel;
using System.ClientModel.Primitives;
using Azure;
using Azure.Core;
using Azure.Identity;
using AwesomeAssertions;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class TableStorageCredentialTests : IDisposable
{
    // Not TableStorageCredential.StorageScope: an independent check of the served scope.
    private const string STORAGE_SCOPE_NAME = KeylessCredentialInputs.StorageScope;
    private const string MANAGEMENT_SCOPE_NAME = "https://management.azure.com/.default";
    private const string INERT_FAILURE_MESSAGE = "Endpoint said " + SyntheticTokenCredential.InertMarker + ".";
    private const string STORAGE_SCOPE_REACHES_INNER = "the storage scope must reach the inner credential, not be refused";
    private const string INNER_SAW_THE_FAILURE = "the failure must come from the inner credential, not a refusal before it is asked";

    private static readonly TokenRequestContext StorageScope = new([STORAGE_SCOPE_NAME]);

    public static TheoryData<Exception> TokenFailures => new()
    {
        new AuthenticationFailedException(INERT_FAILURE_MESSAGE),
        new CredentialUnavailableException($"No identity for {SyntheticTokenCredential.InertMarker}."),
        new InvalidOperationException($"Unexpected {SyntheticTokenCredential.InertMarker}."),
        new OperationCanceledException($"Identity endpoint timed out {SyntheticTokenCredential.InertMarker}."),
    };

    // The credential refuses every token request while the workload-identity token-file variable is set.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public async Task GetTokenAsync_converts_token_failures_to_the_single_sanitized_storage_failure(Exception failure)
    {
        var inner = new SyntheticTokenCredential(_ => throw failure);
        var credential = new TableStorageCredential(() => inner);

        var act = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        var thrown = (await act.Should().ThrowExactlyAsync<RequestFailedException>()).Which;
        AssertSanitized(thrown, failure);
        inner.Calls.Should().Be(1, INNER_SAW_THE_FAILURE);
    }

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public async Task GetTokenAsync_converts_asynchronously_faulted_token_failures_to_the_single_sanitized_storage_failure(
        Exception failure)
    {
        var inner = new SyntheticTokenCredential(_ => throw failure) { FaultAsynchronously = true };
        var credential = new TableStorageCredential(() => inner);

        var act = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        var thrown = (await act.Should().ThrowExactlyAsync<RequestFailedException>()).Which;
        AssertSanitized(thrown, failure);
        inner.Calls.Should().Be(1, INNER_SAW_THE_FAILURE);
    }

    [Fact]
    public async Task A_non_cancellation_failure_is_sanitized_even_when_the_caller_has_cancelled()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var failure = new AuthenticationFailedException(INERT_FAILURE_MESSAGE);
        var inner = new SyntheticTokenCredential(_ => throw failure);
        var credential = new TableStorageCredential(() => inner);
        var cancelled = cts.Token;

        var actAsync = async () => await credential.GetTokenAsync(StorageScope, cancelled);
        var act = () => credential.GetToken(StorageScope, cancelled);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which, failure);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which, failure);
        inner.Calls.Should().Be(2, INNER_SAW_THE_FAILURE);
    }

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public void GetToken_converts_token_failures_to_the_single_sanitized_storage_failure(Exception failure)
    {
        var inner = new SyntheticTokenCredential(_ => throw failure);
        var credential = new TableStorageCredential(() => inner);

        var act = () => credential.GetToken(StorageScope, CancellationToken.None);

        var thrown = act.Should().ThrowExactly<RequestFailedException>().Which;
        AssertSanitized(thrown, failure);
        inner.Calls.Should().Be(1, INNER_SAW_THE_FAILURE);
    }

    [Fact]
    public async Task GetTokenAsync_rethrows_caller_cancellation_as_fresh_cancellation_without_identity_text()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var inner = new SyntheticTokenCredential(_ => throw IdentitySideCancellation()) { FaultAsynchronously = true };
        var credential = new TableStorageCredential(() => inner);
        var cancelled = cts.Token;

        var act = async () => await credential.GetTokenAsync(StorageScope, cancelled);

        AssertFreshCancellation((await act.Should().ThrowExactlyAsync<OperationCanceledException>()).Which, cts.Token);
        inner.Calls.Should().Be(1, INNER_SAW_THE_FAILURE);
    }

    [Fact]
    public void GetToken_rethrows_caller_cancellation_as_fresh_cancellation_without_identity_text()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var inner = new SyntheticTokenCredential(_ => throw IdentitySideCancellation());
        var credential = new TableStorageCredential(() => inner);
        var cancelled = cts.Token;

        var act = () => credential.GetToken(StorageScope, cancelled);

        AssertFreshCancellation(act.Should().ThrowExactly<OperationCanceledException>().Which, cts.Token);
        inner.Calls.Should().Be(1, INNER_SAW_THE_FAILURE);
    }

    public static TheoryData<string[]> NonStorageScopes => new()
    {
        new[] { MANAGEMENT_SCOPE_NAME },
        new[] { STORAGE_SCOPE_NAME, MANAGEMENT_SCOPE_NAME },
        new[] { "https://STORAGE.azure.com/.default" },
        new[] { "https://storage.azure.com/" },
        Array.Empty<string>(),
    };

    [Theory]
    [MemberData(nameof(NonStorageScopes))]
    public async Task Any_scope_but_storage_fails_sanitized_without_contacting_the_identity_endpoint(string[] scopes)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        var credential = new TableStorageCredential(() => inner);
        var context = new TokenRequestContext(scopes);

        var actAsync = async () => await credential.GetTokenAsync(context, CancellationToken.None);
        var act = () => credential.GetToken(context, CancellationToken.None);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which);
        inner.Calls.Should().Be(0);
    }

    // Azure.Core's TokenCredential also exposes System.ClientModel's GetTokenOptions overloads. The wrapper
    // doesn't override them, so they must reach its scope check and sanitization through the overrides,
    // with every requested scope intact (a mixed request that includes storage is refused too).
    [Theory]
    [MemberData(nameof(NonStorageScopes))]
    public async Task The_GetTokenOptions_overloads_refuse_any_scope_but_storage_without_contacting_the_identity_endpoint(
        string[] scopes)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        AuthenticationTokenProvider credential = new TableStorageCredential(() => inner);
        var options = TokenOptions(scopes);

        var actAsync = async () => await credential.GetTokenAsync(options, CancellationToken.None);
        var act = () => credential.GetToken(options, CancellationToken.None);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which);
        inner.Calls.Should().Be(0);
    }

    [Fact]
    public async Task The_GetTokenOptions_overloads_convert_token_failures_to_the_single_sanitized_storage_failure()
    {
        var failure = new AuthenticationFailedException(INERT_FAILURE_MESSAGE);
        var inner = new SyntheticTokenCredential(_ => throw failure);
        AuthenticationTokenProvider credential = new TableStorageCredential(() => inner);
        var options = TokenOptions(STORAGE_SCOPE_NAME);

        var actAsync = async () => await credential.GetTokenAsync(options, CancellationToken.None);
        var act = () => credential.GetToken(options, CancellationToken.None);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which, failure);
        inner.Calls.Should().Be(1, STORAGE_SCOPE_REACHES_INNER);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which, failure);
        inner.Calls.Should().Be(2, STORAGE_SCOPE_REACHES_INNER);
        inner.RequestedScopes.Should().Equal(STORAGE_SCOPE_NAME, STORAGE_SCOPE_NAME);
    }

    [Fact]
    public async Task GetTokenAsync_returns_the_inner_token_when_acquisition_succeeds()
    {
        var expected = new AccessToken(SyntheticTokenCredential.AccessTokenValue, DateTimeOffset.UtcNow.AddMinutes(5));
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => expected));

        var token = await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        token.Should().Be(expected);
    }

    [Fact]
    public async Task A_failure_creating_the_inner_credential_is_sanitized_and_retried_on_the_next_request()
    {
        var creations = 0;
        var credential = new TableStorageCredential(() =>
        {
            Interlocked.Increment(ref creations);
            throw new UriFormatException($"Invalid identity authority {SyntheticTokenCredential.InertMarker}");
        });

        creations.Should().Be(0, "constructing the wrapper must not create the inner credential");

        var act = () => credential.GetToken(StorageScope, CancellationToken.None);
        var actAsync = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which, new UriFormatException());
        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which, new UriFormatException());
        creations.Should().Be(2, "a failed creation is not cached");
    }

    // The wrapper's check and the identity client's own read of the environment are not atomic. An identity client
    // that sees the token-exchange setting in between keeps its exchange for its own life (modelled by
    // RetainingSourceIdentity), so a new identity client for every token request confines that to the one request.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_token_request_uses_a_new_inner_credential_so_a_token_exchange_chosen_in_the_window_does_not_outlive_its_request(
        bool raceSynchronously)
    {
        var exchangeVisible = true;
        var created = new List<RetainingSourceIdentity>();
        var credential = new TableStorageCredential(() =>
        {
            var identity = new RetainingSourceIdentity(() => exchangeVisible);
            created.Add(identity);
            return identity;
        });

        var requestSynchronously = () => credential.GetToken(StorageScope, CancellationToken.None);

        var raced = raceSynchronously
            ? requestSynchronously()
            : await credential.GetTokenAsync(StorageScope, CancellationToken.None);
        exchangeVisible = false;
        var nextAsync = await credential.GetTokenAsync(StorageScope, CancellationToken.None);
        var next = requestSynchronously();

        raced.Token.Should().Be(RetainingSourceIdentity.ExchangedToken,
            "the model is what it claims: an identity client that sees the setting exchanges");
        nextAsync.Token.Should().Be(RetainingSourceIdentity.SystemAssignedToken,
            "a later asynchronous request must not inherit the exchange chosen in the window");
        next.Token.Should().Be(RetainingSourceIdentity.SystemAssignedToken,
            "a later synchronous request must not inherit the exchange chosen in the window");
        created.Should().HaveCount(3).And.OnlyContain(identity => identity.Requests == 1,
            "every token request creates, and asks, its own inner credential");
    }

    private static GetTokenOptions TokenOptions(params string[] scopes) =>
        new(new Dictionary<string, object> { [GetTokenOptions.ScopesPropertyName] = scopes });

    private static OperationCanceledException IdentitySideCancellation() =>
        new TaskCanceledException(
            $"Identity endpoint request cancelled {SyntheticTokenCredential.InertMarker}.",
            new InvalidOperationException(SyntheticTokenCredential.InertMarker));

    private static void AssertFreshCancellation(OperationCanceledException thrown, CancellationToken callerToken)
    {
        thrown.CancellationToken.Should().Be(callerToken);
        thrown.InnerException.Should().BeNull();
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static void AssertSanitized(RequestFailedException thrown)
    {
        thrown.Status.Should().Be(SanitizedTokenFailure.UnauthorizedStatus);
        thrown.ErrorCode.Should().Be(TableStoreFailures.TokenUnavailableErrorCode);
        thrown.Message.Should().Be(TableStoreFailures.TokenUnavailableMessage);
        thrown.InnerException.Should().BeNull();
        SanitizedTokenFailure.Matches(thrown).Should().BeTrue("logged-failure checks recognise exactly this shape");
    }

    private static void AssertSanitized(RequestFailedException thrown, Exception original)
    {
        AssertSanitized(thrown);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker)
            .And.NotContain(original.GetType().Name, "the message is one fixed string with no exception type name");
    }

    // Models Azure.Core 1.62's ManagedIdentityClient: on each token request it creates its token-exchange source if the
    // setting is visible and keeps one it has created for its own life; an attempt that finds no setting is not kept.
    // Synthetic only: it reads no environment variable and contacts nothing.
    private sealed class RetainingSourceIdentity(Func<bool> exchangeVisible) : TokenCredential
    {
        internal const string ExchangedToken = "synthetic-exchanged-token";
        internal const string SystemAssignedToken = "synthetic-system-assigned-token";

        private bool exchanging;

        internal int Requests { get; private set; }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            Requests++;
            exchanging = exchanging || exchangeVisible();
            return new AccessToken(exchanging ? ExchangedToken : SystemAssignedToken, DateTimeOffset.UtcNow.AddMinutes(5));
        }

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
