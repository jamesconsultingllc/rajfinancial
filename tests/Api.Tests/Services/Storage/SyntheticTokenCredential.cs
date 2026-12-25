using System.Collections.Concurrent;
using Azure.Core;
using Azure.Identity;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Offline <see cref="TokenCredential"/> double. Never contacts an identity endpoint; every
/// call records the requested scopes and runs <c>onGetToken</c>, which either returns a fake
/// token or throws. With <see cref="FaultAsynchronously"/>, <c>GetTokenAsync</c> yields first and
/// then faults the returned task, as a real identity-endpoint call does.
/// </summary>
internal sealed class SyntheticTokenCredential(Func<CancellationToken, AccessToken> onGetToken) : TokenCredential
{
    /// <summary>Inert text placed in synthetic identity failures to prove it is never surfaced.</summary>
    public const string InertMarker = "INERTMARKER7f3a";

    /// <summary>The value of the fake access tokens that successful synthetic credentials return.</summary>
    public const string AccessTokenValue = "synthetic-not-a-token";

    private readonly ConcurrentQueue<string> requestedScopes = new();
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public IReadOnlyCollection<string> RequestedScopes => requestedScopes;

    public bool FaultAsynchronously { get; init; }

    /// <summary>
    /// The type of the exception the failing factories' credentials throw, so tests can check that it
    /// never surfaces; null for credentials built directly.
    /// </summary>
    public Type? FailureType { get; private init; }

    public static SyntheticTokenCredential FailingWithMarker() =>
        new(_ => throw new AuthenticationFailedException(
            $"Synthetic identity endpoint failure {InertMarker} for resource {InertMarker}."))
        {
            FaultAsynchronously = true,
            FailureType = typeof(AuthenticationFailedException),
        };

    /// <summary>
    /// Identity-endpoint timeout: an <see cref="OperationCanceledException"/> that the caller did
    /// not request.
    /// </summary>
    public static SyntheticTokenCredential TimingOutWithMarker() =>
        new(_ => throw new OperationCanceledException($"Synthetic identity endpoint timeout {InertMarker}."))
        {
            FaultAsynchronously = true,
            FailureType = typeof(OperationCanceledException),
        };

    /// <summary>A credential that must never be asked for a token (tripwire for offline tests).</summary>
    public static SyntheticTokenCredential NeverCalled() =>
        new(_ => throw new InvalidOperationException("Synthetic credential must not be called in this test."));

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        Record(requestContext);
        return onGetToken(cancellationToken);
    }

    public override ValueTask<AccessToken> GetTokenAsync(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken)
    {
        Record(requestContext);
        return FaultAsynchronously
            ? YieldThenGetTokenAsync(cancellationToken)
            : new ValueTask<AccessToken>(onGetToken(cancellationToken));
    }

    private async ValueTask<AccessToken> YieldThenGetTokenAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        return onGetToken(cancellationToken);
    }

    private void Record(TokenRequestContext requestContext)
    {
        Interlocked.Increment(ref calls);
        foreach (var scope in requestContext.Scopes)
            requestedScopes.Enqueue(scope);
    }
}
