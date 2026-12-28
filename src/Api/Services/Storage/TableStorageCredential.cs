using Azure;
using Azure.Core;
using Azure.Identity;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// The only <see cref="TokenCredential"/> used by the keyless Table Storage path (AB#674).
/// Registered in DI with <c>TryAddSingleton</c>, so production resolves
/// <see cref="CreateSystemAssigned"/> and tests can register a synthetic inner credential first.
/// </summary>
/// <remarks>
/// <para>
/// <b>No implicit credentials:</b> production wraps
/// <c>new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)</c> — never
/// <c>DefaultAzureCredential</c>, chained, environment or developer credentials — so this application
/// adds no credential chain that could silently pick up a secret or a developer login. Enforced by
/// <c>TableStorageCredentialInvariantsTests</c>. On the supported Function App host, the one traced way the
/// identity client itself can use another identity is the workload-identity token exchange described below;
/// identity sources it may select in other host environments (for example Service Fabric, where the cluster
/// configuration determines the identity) are not traced.
/// </para>
/// <para>
/// <b>Sanitized failures:</b> any failure to create the inner credential or obtain a token (for example
/// <see cref="AuthenticationFailedException"/> or <see cref="CredentialUnavailableException"/>)
/// is rethrown as a <see cref="RequestFailedException"/> with status 401, error code
/// <see cref="TokenUnavailableErrorCode"/>, the single fixed <see cref="TokenUnavailableMessage"/>
/// and no inner exception. The stores already treat <see cref="RequestFailedException"/> as
/// "storage unavailable", so the rate-limit failure modes, fail-closed confirm issue/claim and
/// best-effort abandon/cleanup apply unchanged, and identity-endpoint exception text never reaches
/// this application's logs, the stores' activity status/tags or responses. Cancellation requested by
/// the caller stays cancellation, rethrown as a fresh <see cref="OperationCanceledException"/> for the
/// caller's token so no identity-side text travels with it.
/// </para>
/// <para>
/// <b>Storage scope only:</b> a request for any scope other than <see cref="StorageScope"/>
/// fails the same way without contacting the identity endpoint, so the credential cannot mint
/// tokens for other Azure resources even if it were reused.
/// </para>
/// <para>
/// <b>No token exchange:</b> while <see cref="TableStorageTokenExchangeGuard.FederatedTokenFileVariable"/>
/// is set, the system-assigned identity client can exchange a workload-identity token instead
/// (<see cref="TableStorageTokenExchangeGuard"/>). Every storage-scope token request then fails with a
/// <see cref="RequestFailedException"/> with status 401, error code <see cref="WorkloadIdentityRefusedErrorCode"/>,
/// the fixed <see cref="WorkloadIdentityRefusedMessage"/> (which names the variable, never its value) and no
/// inner exception, without creating the inner credential or contacting the identity endpoint. The variable
/// is checked on every token request, after the scope check, not on every storage request: the Tables client
/// reuses a cached token, so a refusal may reach the stores, and their logs, only when a request needs a new
/// token; how Azure.Core's token cache handles and reports a refused refresh is not traced here. Startup
/// validation reads the variable once per host for each options
/// type (<see cref="TableStorageTokenExchangeStartupCheck"/>), so configuration reloads do not re-check it; this
/// per-request check is what refuses a variable that appears after startup, and startup validation rejects it
/// at the next start. The check is not atomic with the identity client's own read of the environment: a change
/// between the two is not detected. An identity client that sees the variable, with its tenant and client variables,
/// in that window creates its token-exchange source and keeps it for its own life (Azure.Core 1.62), so this wrapper
/// creates a new identity client for every token request: the exchange ends with that request, but the token it
/// obtained may come from a workload identity, which the Tables client may reuse, at most until it expires. A
/// token is known to come from the system-assigned identity only if the variable stayed unset from this check until
/// the identity client read the environment. Changing a running process's environment requires code running in that
/// process. Each identity client builds its own HTTP pipeline over Azure.Core's shared default transport and gives
/// MSAL an HttpClient over that pipeline (Azure.Core 1.62, MSAL 4.84), so, on that path, no connection pool is
/// created per request. MSAL replaces that transport for its Service Fabric identity source's server-certificate
/// check, and on a host that supports mTLS proof of possession Azure.Core does not give MSAL the pipeline for the token
/// request, so MSAL uses an HTTP client of its own for it (not traced). The Tables client asks for a new token when it
/// holds none, when the one it holds is due for refresh, or when the service answers 401 with an authentication
/// challenge (per the SDK documentation, not traced).
/// </para>
/// <para>
/// Azure.Identity's own <c>Azure-Identity</c> EventSource and its activity still observe the raw
/// failure. Neither is exported by this application; filter them before ever forwarding Azure SDK
/// logs or traces. The identity endpoint is called over <c>HttpClient</c>, so the existing HttpClient
/// instrumentation may still record that call as a client span (endpoint, status and error type, not
/// this credential's exception text).
/// </para>
/// </remarks>
internal sealed class TableStorageCredential : TokenCredential
{
    /// <summary>Error code carried by the sanitized storage failure.</summary>
    public const string TokenUnavailableErrorCode = "TableStorageTokenUnavailable";

    /// <summary>The only message carried by the sanitized storage failure.</summary>
    public const string TokenUnavailableMessage =
        "Managed-identity token for Azure Table Storage is unavailable. Identity details are omitted; " +
        "check that the Function App's system-assigned identity is enabled and its identity endpoint is reachable.";

    /// <summary>Error code carried by the refusal while the token-exchange setting is present.</summary>
    public const string WorkloadIdentityRefusedErrorCode = "TableStorageWorkloadIdentityRefused";

    /// <summary>The only message carried by that refusal. It names the variable, never its value.</summary>
    public const string WorkloadIdentityRefusedMessage =
        "Managed-identity token for Azure Table Storage was refused because " +
        TableStorageTokenExchangeGuard.FederatedTokenFileVariable + " is set, which can make the identity client " +
        "exchange a workload-identity token instead of using the Function App's system-assigned identity. " +
        "Unset that variable for this host, or switch the store back to connection-string authentication; " +
        "the variable's value is not shown.";

    /// <summary>The only token scope served: the Azure Storage data plane.</summary>
    public const string StorageScope = "https://storage.azure.com/.default";

    private const int UNAUTHORIZED_STATUS = 401;

    private readonly Func<TokenCredential> createInner;

    /// <summary>
    /// Keeps the factory and creates a new inner credential for every storage-scope token request that the
    /// token-exchange check lets through, so whatever an identity client decides from the environment lasts only for
    /// that request. A failure while creating it (for example an identity setting the SDK constructor rejects) is
    /// sanitized like any other token failure instead of escaping from dependency resolution, and the next token
    /// request tries again.
    /// </summary>
    /// <param name="createInner">Creates the credential that actually acquires tokens.</param>
    public TableStorageCredential(Func<TokenCredential> createInner)
    {
        ArgumentNullException.ThrowIfNull(createInner);
        this.createInner = createInner;
    }

    /// <summary>
    /// Production default: the Function App's system-assigned managed identity. Resolving it
    /// creates no identity client and performs no I/O; an identity client is created, and a token
    /// requested, only when a keyless store needs a new token.
    /// </summary>
    /// <param name="services">Unused; matches the DI factory signature.</param>
    /// <remarks>
    /// The explicit delegate creation (not a cached method group) keeps the hand-over a straight-line
    /// instruction sequence that the architecture tests can prove.
    /// </remarks>
    public static TableStorageCredential CreateSystemAssigned(IServiceProvider services) =>
        new(new Func<TokenCredential>(CreateSystemAssignedIdentity));

    private static TokenCredential CreateSystemAssignedIdentity() =>
        new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);

    /// <inheritdoc />
    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        if (!IsStorageScope(requestContext))
            throw Unavailable();

        if (TableStorageTokenExchangeGuard.IsTokenExchangeConfigured())
            throw Refused();

        try
        {
            return createInner().GetToken(requestContext, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception)
        {
            throw Unavailable();
        }
    }

    /// <inheritdoc />
    public override async ValueTask<AccessToken> GetTokenAsync(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken)
    {
        if (!IsStorageScope(requestContext))
            throw Unavailable();

        if (TableStorageTokenExchangeGuard.IsTokenExchangeConfigured())
            throw Refused();

        try
        {
            return await createInner().GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception)
        {
            // Includes an OperationCanceledException without caller cancellation (for example an
            // identity-endpoint timeout): a token failure like any other.
            throw Unavailable();
        }
    }

    private static bool IsStorageScope(TokenRequestContext requestContext) =>
        requestContext.Scopes is [StorageScope];

    private static RequestFailedException Unavailable() =>
        new(UNAUTHORIZED_STATUS, TokenUnavailableMessage, TokenUnavailableErrorCode, innerException: null);

    private static RequestFailedException Refused() =>
        new(UNAUTHORIZED_STATUS, WorkloadIdentityRefusedMessage, WorkloadIdentityRefusedErrorCode, innerException: null);
}
