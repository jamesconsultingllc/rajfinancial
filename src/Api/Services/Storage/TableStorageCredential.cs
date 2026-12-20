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
/// <c>DefaultAzureCredential</c>, chained, environment or developer credentials — so the path
/// cannot silently pick up a secret, a developer login or another identity. Enforced by
/// <c>TableStorageCredentialInvariantsTests</c>.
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

    /// <summary>The only token scope served: the Azure Storage data plane.</summary>
    public const string StorageScope = "https://storage.azure.com/.default";

    private const int UnauthorizedStatus = 401;

    private readonly Lazy<TokenCredential> inner;

    /// <summary>
    /// Defers creating the inner credential to the first token request, so a failure while
    /// creating it (for example an identity setting the SDK constructor rejects) is sanitized like
    /// any other token failure instead of escaping from dependency resolution. A failed creation is
    /// not cached; the next token request tries again.
    /// </summary>
    /// <param name="createInner">Creates the credential that actually acquires tokens.</param>
    public TableStorageCredential(Func<TokenCredential> createInner)
    {
        ArgumentNullException.ThrowIfNull(createInner);
        inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// Production default: the Function App's system-assigned managed identity. Resolving it
    /// creates no identity client and performs no I/O; the identity client is created, and a token
    /// requested, only when a keyless store first sends a request.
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

        try
        {
            return inner.Value.GetToken(requestContext, cancellationToken);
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

        try
        {
            return await inner.Value.GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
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
        new(UnauthorizedStatus, TokenUnavailableMessage, TokenUnavailableErrorCode, innerException: null);
}
