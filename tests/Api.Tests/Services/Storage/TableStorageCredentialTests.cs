using System.ClientModel;
using System.ClientModel.Primitives;
using Azure;
using Azure.Core;
using Azure.Identity;
using FluentAssertions;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageCredentialTests
{
    // Deliberately a literal, not TableStorageCredential.StorageScope: an independent check of the served scope.
    private const string StorageScopeName = "https://storage.azure.com/.default";
    private const string ManagementScopeName = "https://management.azure.com/.default";
    private const string InertFailureMessage = "Endpoint said " + SyntheticTokenCredential.InertMarker + ".";
    private const string StorageScopeReachesInner = "the storage scope must reach the inner credential, not be refused";

    private static readonly TokenRequestContext StorageScope = new([StorageScopeName]);

    public static TheoryData<Exception> TokenFailures => new()
    {
        new AuthenticationFailedException(InertFailureMessage),
        new CredentialUnavailableException($"No identity for {SyntheticTokenCredential.InertMarker}."),
        new InvalidOperationException($"Unexpected {SyntheticTokenCredential.InertMarker}."),
        new OperationCanceledException($"Identity endpoint timed out {SyntheticTokenCredential.InertMarker}."),
    };

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public async Task GetTokenAsync_converts_token_failures_to_the_single_sanitized_storage_failure(Exception failure)
    {
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => throw failure));

        var act = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        var thrown = (await act.Should().ThrowExactlyAsync<RequestFailedException>()).Which;
        AssertSanitized(thrown, failure);
    }

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public async Task GetTokenAsync_converts_asynchronously_faulted_token_failures_to_the_single_sanitized_storage_failure(
        Exception failure)
    {
        var credential = new TableStorageCredential(() =>
            new SyntheticTokenCredential(_ => throw failure) { FaultAsynchronously = true });

        var act = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        var thrown = (await act.Should().ThrowExactlyAsync<RequestFailedException>()).Which;
        AssertSanitized(thrown, failure);
    }

    [Fact]
    public async Task A_non_cancellation_failure_is_sanitized_even_when_the_caller_has_cancelled()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var failure = new AuthenticationFailedException(InertFailureMessage);
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => throw failure));

        var actAsync = async () => await credential.GetTokenAsync(StorageScope, cts.Token);
        var act = () => credential.GetToken(StorageScope, cts.Token);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which, failure);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which, failure);
    }

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public void GetToken_converts_token_failures_to_the_single_sanitized_storage_failure(Exception failure)
    {
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => throw failure));

        var act = () => credential.GetToken(StorageScope, CancellationToken.None);

        var thrown = act.Should().ThrowExactly<RequestFailedException>().Which;
        AssertSanitized(thrown, failure);
    }

    [Fact]
    public async Task GetTokenAsync_rethrows_caller_cancellation_as_fresh_cancellation_without_identity_text()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var credential = new TableStorageCredential(() =>
            new SyntheticTokenCredential(_ => throw IdentitySideCancellation()) { FaultAsynchronously = true });

        var act = async () => await credential.GetTokenAsync(StorageScope, cts.Token);

        AssertFreshCancellation((await act.Should().ThrowExactlyAsync<OperationCanceledException>()).Which, cts.Token);
    }

    [Fact]
    public void GetToken_rethrows_caller_cancellation_as_fresh_cancellation_without_identity_text()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => throw IdentitySideCancellation()));

        var act = () => credential.GetToken(StorageScope, cts.Token);

        AssertFreshCancellation(act.Should().ThrowExactly<OperationCanceledException>().Which, cts.Token);
    }

    public static TheoryData<string[]> NonStorageScopes => new()
    {
        new[] { ManagementScopeName },
        new[] { StorageScopeName, ManagementScopeName },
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
        var failure = new AuthenticationFailedException(InertFailureMessage);
        var inner = new SyntheticTokenCredential(_ => throw failure);
        AuthenticationTokenProvider credential = new TableStorageCredential(() => inner);
        var options = TokenOptions(StorageScopeName);

        var actAsync = async () => await credential.GetTokenAsync(options, CancellationToken.None);
        var act = () => credential.GetToken(options, CancellationToken.None);

        AssertSanitized((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which, failure);
        inner.Calls.Should().Be(1, StorageScopeReachesInner);
        AssertSanitized(act.Should().ThrowExactly<RequestFailedException>().Which, failure);
        inner.Calls.Should().Be(2, StorageScopeReachesInner);
        inner.RequestedScopes.Should().Equal(StorageScopeName, StorageScopeName);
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
        thrown.ErrorCode.Should().Be(TableStorageCredential.TokenUnavailableErrorCode);
        thrown.Message.Should().Be(TableStorageCredential.TokenUnavailableMessage);
        thrown.InnerException.Should().BeNull();
        SanitizedTokenFailure.Matches(thrown).Should().BeTrue("logged-failure checks recognise exactly this shape");
    }

    private static void AssertSanitized(RequestFailedException thrown, Exception original)
    {
        AssertSanitized(thrown);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker)
            .And.NotContain(original.GetType().Name, "the message is one fixed string with no exception type name");
    }
}
