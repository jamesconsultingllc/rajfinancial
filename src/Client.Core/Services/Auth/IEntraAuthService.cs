namespace RajFinancial.Client.Core.Services.Auth;

/// <summary>
/// Headless abstraction over Entra External ID authentication. Implementations
/// live in <c>Client.App</c> (MSAL.NET-backed) or in test projects (in-memory fake).
/// </summary>
/// <remarks>
/// Interface deliberately exposes no MSAL types so <c>Client.Core</c> stays
/// UI-framework-agnostic and the architecture invariant (Plan A §3.4) holds.
/// </remarks>
public interface IEntraAuthService
{
    /// <summary>Last-observed auth state. Updated by sign-in/out and silent refresh.</summary>
    AuthState Current { get; }

    /// <summary>Raised after <see cref="Current"/> changes.</summary>
    event EventHandler<AuthState>? AuthStateChanged;

    /// <summary>
    /// Attempt silent restoration from the persisted token cache. Safe to call on
    /// startup before any UI is shown. Returns the resulting state.
    /// </summary>
    Task<AuthState> TryRestoreAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Interactive sign-in. Opens the system browser to the Entra authorize endpoint
    /// and waits for the redirect on the loopback listener.
    /// </summary>
    Task<AuthState> SignInAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sign out: clears the persisted token cache and resets <see cref="Current"/>
    /// to <see cref="AuthState.SignedOut"/>.
    /// </summary>
    Task SignOutAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Acquire an access token for the requested scope.
    /// </summary>
    /// <param name="scope">
    /// Single Entra scope, e.g. <c>api://rajfinancial-api-dev/user_impersonation</c>.
    /// </param>
    /// <param name="allowInteraction">
    /// When <c>true</c>, falls back to a single interactive sign-in if the silent
    /// path reports that user interaction is required. When <c>false</c> (default),
    /// surfaces that condition as <see cref="InteractionRequiredException"/> so the
    /// caller can decide whether to prompt — desktop background calls (e.g. the
    /// startup profile load) should leave this <c>false</c> to avoid popping a
    /// system-browser sign-in window unexpectedly.
    /// </param>
    /// <param name="cancellationToken">Cancellation for both silent and interactive paths.</param>
    /// <returns>The bearer access token (raw JWT, no <c>Bearer</c> prefix).</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no account is signed in.
    /// </exception>
    /// <exception cref="InteractionRequiredException">
    /// Thrown when <paramref name="allowInteraction"/> is <c>false</c> and silent
    /// acquisition cannot complete (e.g. expired refresh token, consent required).
    /// </exception>
    Task<string> GetAccessTokenAsync(string scope, bool allowInteraction = false, CancellationToken cancellationToken = default);
}
