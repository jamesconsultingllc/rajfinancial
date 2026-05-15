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
}
