using Azure;
using Azure.Core;
using Azure.Identity;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageCredentialTests
{
    // Deliberately a literal, not TableStorageCredential.StorageScope: an independent check of the served scope.
    private static readonly TokenRequestContext StorageScope = new(["https://storage.azure.com/.default"]);

    public static TheoryData<Exception> TokenFailures => new()
    {
        new AuthenticationFailedException($"Endpoint said {SyntheticTokenCredential.InertMarker}."),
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
        var failure = new AuthenticationFailedException($"Endpoint said {SyntheticTokenCredential.InertMarker}.");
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
        new[] { "https://management.azure.com/.default" },
        new[] { "https://storage.azure.com/.default", "https://management.azure.com/.default" },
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

    [Fact]
    public async Task GetTokenAsync_returns_the_inner_token_when_acquisition_succeeds()
    {
        var expected = new AccessToken("synthetic-not-a-token", DateTimeOffset.UtcNow.AddMinutes(5));
        var credential = new TableStorageCredential(() => new SyntheticTokenCredential(_ => expected));

        var token = await credential.GetTokenAsync(StorageScope, CancellationToken.None);

        token.Should().Be(expected);
    }

    [Fact]
    public void CreateSystemAssigned_defers_creating_the_identity_client()
    {
        // Which identity client the deferred factory builds is proven from IL by the architecture
        // tests, so no real Azure.Identity client is constructed here.
        var credential = TableStorageCredential.CreateSystemAssigned(new ServiceCollection().BuildServiceProvider());

        TableStorageCredentialProbe.IsInnerCreated(credential).Should().BeFalse(
            "resolving the credential must not create the identity client");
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
        thrown.Status.Should().Be(401);
        thrown.ErrorCode.Should().Be(TableStorageCredential.TokenUnavailableErrorCode);
        thrown.Message.Should().Be(TableStorageCredential.TokenUnavailableMessage);
        thrown.InnerException.Should().BeNull();
    }

    private static void AssertSanitized(RequestFailedException thrown, Exception original)
    {
        thrown.Status.Should().Be(401);
        thrown.ErrorCode.Should().Be(TableStorageCredential.TokenUnavailableErrorCode);
        thrown.Message.Should().Be(TableStorageCredential.TokenUnavailableMessage);
        thrown.InnerException.Should().BeNull();
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker)
            .And.NotContain(original.GetType().Name, "the message is one fixed string with no exception type name");
    }
}
