namespace RajFinancial.Client.Core.Services.Auth;

/// <summary>
/// Snapshot of the current authentication state for binding into the UI.
/// </summary>
/// <param name="IsAuthenticated">True if a valid signed-in account is cached.</param>
/// <param name="DisplayName">
/// User-facing display name from the ID token (claim: <c>name</c>). Falls back to
/// <see cref="Username"/> when no <c>name</c> claim is present.
/// </param>
/// <param name="Username">
/// MSAL account username (UPN / preferred_username). Stable identifier for display
/// when <see cref="DisplayName"/> is unavailable.
/// </param>
/// <param name="ObjectId">
/// Entra <c>oid</c> claim — the canonical, immutable user id within the tenant. Used
/// for IDOR scoping on backend calls.
/// </param>
/// <remarks>
/// <para>
/// Headless record (no Avalonia or MSAL dependencies) so view-models and unit tests
/// can produce/consume auth state without booting the platform.
/// </para>
/// <para>
/// <see cref="SignedOut"/> is the canonical "not signed in" instance — prefer using
/// it over allocating fresh empty records.
/// </para>
/// </remarks>
public sealed record AuthState(
    bool IsAuthenticated,
    string DisplayName,
    string Username,
    string ObjectId)
{
    /// <summary>Canonical signed-out state.</summary>
    public static readonly AuthState SignedOut = new(
        IsAuthenticated: false,
        DisplayName: string.Empty,
        Username: string.Empty,
        ObjectId: string.Empty);
}
