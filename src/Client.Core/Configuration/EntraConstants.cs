// S1075: Hardcoded URLs (authority + loopback redirect) are intentional for the
// Phase 1a walking skeleton. Move to IOptions-bound settings before prod release.
#pragma warning disable S1075

namespace RajFinancial.Client.Core.Configuration;

/// <summary>
/// Entra External ID (CIAM) constants for the Avalonia desktop client.
/// </summary>
/// <remarks>
/// <para>
/// Phase 1a scaffold: dev-tenant values are baked in as constants. When a real
/// prod-vs-dev environment story is needed, these flip to <c>IOptions</c>-bound
/// settings loaded from <c>appsettings.{Env}.json</c> + user secrets / env vars.
/// </para>
/// <para>
/// The desktop client shares its Entra app registration (<c>rajfinancial-spa-dev</c>)
/// with the React SPA — a "Mobile and desktop applications" platform with the
/// loopback redirect URI has been added to the SPA registration. Before a public
/// release, split into a dedicated desktop public client registration so audit logs
/// and Conditional Access policies can be governed independently.
/// </para>
/// </remarks>
public static class EntraConstants
{
    /// <summary>External ID (CIAM) authority URL for the dev tenant.</summary>
    public const string Authority =
        "https://rajfinancialdev.ciamlogin.com/rajfinancialdev.onmicrosoft.com";

    /// <summary>Entra tenant id (rajfinancialdev.onmicrosoft.com).</summary>
    public const string TenantId = "496527a2-41f8-4297-a979-c916e7255a22";

    /// <summary>
    /// Public client application id. Currently shares the SPA app registration
    /// (<c>rajfinancial-spa-dev</c>) which has both SPA and Mobile/Desktop platforms
    /// configured. Will be split into a dedicated desktop public client before GA.
    /// </summary>
    public const string ClientId = "2d6a08c7-b142-4d53-a307-9ac75bae75eb";

    /// <summary>
    /// Loopback redirect URI registered on the Entra app for the Mobile and desktop
    /// applications platform. <c>http://localhost</c> (no port, no path) lets MSAL.NET
    /// pick an available port at runtime — the most portable cross-platform option.
    /// </summary>
    public const string RedirectUri = "http://localhost";

    /// <summary>
    /// OpenID Connect scope set requested at sign-in. <c>offline_access</c> enables
    /// silent refresh; <c>profile</c> + <c>email</c> populate the ID token claims used
    /// to display the signed-in user.
    /// </summary>
    public static readonly IReadOnlyList<string> LoginScopes =
        ["openid", "profile", "email", "offline_access"];

    /// <summary>
    /// API scope requested when calling the RAJ Financial Azure Functions API.
    /// </summary>
    /// <remarks>
    /// Reserved for the follow-up PR that introduces <c>MemoryPackApiClient</c>.
    /// Kept here so all auth identifiers live in one place.
    /// </remarks>
    public const string ApiScope = "api://rajfinancial-api-dev/user_impersonation";

    /// <summary>
    /// Token cache file name written under <c>LocalApplicationData/RajFinancial</c>.
    /// </summary>
    public const string TokenCacheFileName = "msal_token_cache.bin";

    /// <summary>Token cache directory name under <c>LocalApplicationData</c>.</summary>
    public const string TokenCacheDirectory = "RajFinancial";

    /// <summary>Token cache keychain service name (macOS) / scheme name (Linux).</summary>
    public const string TokenCacheKeychainService = "rajfinancial.msal.cache";

    /// <summary>Token cache keychain account name (macOS).</summary>
    public const string TokenCacheKeychainAccount = "MSALCache";
}
