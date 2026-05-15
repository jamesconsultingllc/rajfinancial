namespace RajFinancial.Client.Core.Services.Auth;

/// <summary>
/// Thrown by <see cref="IEntraAuthService.GetAccessTokenAsync"/> when silent token
/// acquisition cannot complete and the caller has opted out of interactive fallback.
/// </summary>
/// <remarks>
/// Background callers (e.g. an automatic profile load on app launch) catch this to
/// surface a typed re-auth signal rather than have an unexpected sign-in window
/// pop while the user wasn't looking. User-initiated paths (the Sign In button)
/// pass <c>allowInteraction: true</c> and never see this exception.
/// </remarks>
public sealed class InteractionRequiredException : Exception
{
    /// <summary>Scope that triggered the interaction requirement.</summary>
    public string Scope { get; }

    /// <summary>Creates a new <see cref="InteractionRequiredException"/>.</summary>
    public InteractionRequiredException(string scope, Exception? inner = null)
        : base($"Interactive sign-in is required to acquire a token for scope '{scope}'.", inner)
    {
        Scope = scope;
    }
}
