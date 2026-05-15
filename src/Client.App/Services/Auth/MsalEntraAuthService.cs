using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using RajFinancial.Client.Core.Configuration;
using RajFinancial.Client.Core.Services.Auth;

namespace RajFinancial.Client.App.Services.Auth;

/// <summary>
/// MSAL.NET-backed implementation of <see cref="IEntraAuthService"/> using a
/// cross-platform on-disk encrypted token cache.
/// </summary>
/// <remarks>
/// <para>
/// Implementation notes:
/// <list type="bullet">
///   <item>
///     <description>
///       Uses the system browser via the loopback listener (no embedded WebView) so
///       password managers and conditional access work as users expect.
///     </description>
///   </item>
///   <item>
///     <description>
///       Token cache backing: DPAPI on Windows, Keychain on macOS, libsecret on Linux.
///       Cache lives at <c>%LocalAppData%/RajFinancial/msal_token_cache.bin</c>.
///       On Linux hosts without libsecret, cache attachment will fail and is logged;
///       sign-in still works for the duration of the process but tokens are not
///       persisted across runs (no plaintext-on-disk fallback by design).
///     </description>
///   </item>
///   <item>
///     <description>
///       Single-account model — assumes one user per desktop install. Multi-account
///       support arrives if/when the desktop becomes a multi-tenant advisor console.
///     </description>
///   </item>
/// </list>
/// </para>
/// </remarks>
internal sealed partial class MsalEntraAuthService : IEntraAuthService, IAsyncDisposable
{
    private readonly ILogger<MsalEntraAuthService> logger;
    private readonly IPublicClientApplication pca;
    private readonly SemaphoreSlim cacheInitGate = new(1, 1);
    private MsalCacheHelper? cacheHelper;
    private AuthState current = AuthState.SignedOut;

    /// <summary>Creates the MSAL public client application; cache attachment is lazy.</summary>
    public MsalEntraAuthService(ILogger<MsalEntraAuthService> logger)
    {
        this.logger = logger;
        pca = PublicClientApplicationBuilder
            .Create(EntraConstants.ClientId)
            .WithAuthority(EntraConstants.Authority)
            .WithRedirectUri(EntraConstants.RedirectUri)
            .Build();
    }

    /// <inheritdoc />
    public AuthState Current => current;

    /// <inheritdoc />
    public event EventHandler<AuthState>? AuthStateChanged;

    /// <inheritdoc />
    public async Task<AuthState> TryRestoreAsync(CancellationToken cancellationToken = default)
    {
        await EnsureCacheAttachedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var accounts = await pca.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault();
            if (account is null)
            {
                LogSilentRestoreNoAccount();
                return UpdateState(AuthState.SignedOut);
            }

            var result = await pca
                .AcquireTokenSilent(EntraConstants.LoginScopes, account)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);

            LogSilentRestoreOk(result.Account.Username);
            return UpdateState(ToAuthState(result));
        }
        catch (OperationCanceledException)
        {
            // Honor caller cancellation explicitly — never swallow it via the generic catch.
            throw;
        }
        catch (MsalUiRequiredException)
        {
            LogSilentRestoreUiRequired();
            return UpdateState(AuthState.SignedOut);
        }
        catch (Exception ex)
        {
            LogSilentRestoreFailed(ex);
            return UpdateState(AuthState.SignedOut);
        }
    }

    /// <inheritdoc />
    public async Task<AuthState> SignInAsync(CancellationToken cancellationToken = default)
    {
        await EnsureCacheAttachedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await pca
                .AcquireTokenInteractive(EntraConstants.LoginScopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);

            LogInteractiveSignInOk(result.Account.Username);
            return UpdateState(ToAuthState(result));
        }
        catch (OperationCanceledException)
        {
            LogInteractiveSignInCancelled();
            throw;
        }
        catch (MsalException ex)
        {
            LogInteractiveSignInFailed(ex, ex.ErrorCode);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await EnsureCacheAttachedAsync(cancellationToken).ConfigureAwait(false);
        var accounts = (await pca.GetAccountsAsync().ConfigureAwait(false)).ToList();
        foreach (var account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await pca.RemoveAsync(account).ConfigureAwait(false);
        }
        LogSignedOut(accounts.Count);
        UpdateState(AuthState.SignedOut);
    }

    /// <inheritdoc />
    public async Task<string> GetAccessTokenAsync(string scope, bool allowInteraction = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        await EnsureCacheAttachedAsync(cancellationToken).ConfigureAwait(false);
        var accounts = await pca.GetAccountsAsync().ConfigureAwait(false);
        var account = accounts.FirstOrDefault()
            ?? throw new InvalidOperationException(
                "No signed-in Entra account; call SignInAsync before requesting an access token.");

        string[] scopes = [scope];
        try
        {
            var result = await pca
                .AcquireTokenSilent(scopes, account)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            LogAccessTokenSilentOk(scope);
            return result.AccessToken;
        }
        catch (MsalUiRequiredException uiEx)
        {
            LogAccessTokenUiRequired(scope);
            if (!allowInteraction)
            {
                // Surface a typed re-auth signal so background callers (e.g. the
                // startup profile load) can prompt the user explicitly instead of
                // having a sign-in window pop while no foreground UI is ready.
                throw new InteractionRequiredException(scope, uiEx);
            }
            var result = await pca
                .AcquireTokenInteractive(scopes)
                .WithAccount(account)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            LogAccessTokenInteractiveOk(scope);
            return result.AccessToken;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (cacheHelper is not null)
        {
            cacheHelper.UnregisterCache(pca.UserTokenCache);
            cacheHelper = null;
        }
        cacheInitGate.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private static AuthState ToAuthState(AuthenticationResult result)
    {
        string displayName = result.ClaimsPrincipal?.FindFirst("name")?.Value
            ?? result.ClaimsPrincipal?.FindFirst(ClaimTypes.Name)?.Value
            ?? result.Account.Username;

        string objectId = result.ClaimsPrincipal?.FindFirst("oid")?.Value
            ?? result.Account.HomeAccountId?.ObjectId
            ?? string.Empty;

        return new AuthState(
            IsAuthenticated: true,
            DisplayName: displayName,
            Username: result.Account.Username,
            ObjectId: objectId);
    }

    private AuthState UpdateState(AuthState next)
    {
        current = next;
        AuthStateChanged?.Invoke(this, next);
        return next;
    }

    private async Task EnsureCacheAttachedAsync(CancellationToken cancellationToken = default)
    {
        if (cacheHelper is not null) return;

        await cacheInitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cacheHelper is not null) return;

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                EntraConstants.TokenCacheDirectory);

            var props = new StorageCreationPropertiesBuilder(
                    EntraConstants.TokenCacheFileName,
                    cacheDir)
                .WithMacKeyChain(
                    serviceName: EntraConstants.TokenCacheKeychainService,
                    accountName: EntraConstants.TokenCacheKeychainAccount)
                .WithLinuxKeyring(
                    schemaName: EntraConstants.TokenCacheKeychainService,
                    collection: MsalCacheHelper.LinuxKeyRingDefaultCollection,
                    secretLabel: "MSAL token cache",
                    attribute1: new KeyValuePair<string, string>("Version", "1"),
                    attribute2: new KeyValuePair<string, string>("Product", "RajFinancial"))
                .Build();

            try
            {
                cacheHelper = await MsalCacheHelper.CreateAsync(props).ConfigureAwait(false);
                cacheHelper.RegisterCache(pca.UserTokenCache);
                LogCacheAttached(cacheDir);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Honor the documented "soft-fail" contract from the class
                // remarks: on Linux without libsecret (or any other secure-store
                // failure) we log and continue with an in-memory-only cache.
                // Sign-in still works for the lifetime of the process; tokens
                // simply aren't persisted across runs.
                LogCacheAttachFailed(ex, cacheDir);
                cacheHelper = null;
            }
        }
        finally
        {
            cacheInitGate.Release();
        }
    }
}
