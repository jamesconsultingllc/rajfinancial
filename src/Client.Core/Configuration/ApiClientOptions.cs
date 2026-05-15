// S1075: Default base URL is a hardcoded loopback intended for local dev only.
// Release builds override via IOptions binding from configuration. The constant
// stays for fail-safe defaulting and is documented as such on DefaultBaseUrl.
#pragma warning disable S1075

namespace RajFinancial.Client.Core.Configuration;

/// <summary>
/// Configuration for the RAJ Financial API client.
/// </summary>
/// <remarks>
/// Bound via the standard <c>IOptions&lt;T&gt;</c> pattern. Defaults target the local dev
/// Functions host; release builds override <see cref="BaseUrl"/> through configuration.
/// </remarks>
public sealed class ApiClientOptions
{
    /// <summary>Configuration section name (<c>"ApiClient"</c>).</summary>
    public const string SectionName = "ApiClient";

    /// <summary>Default base URL for the Azure Functions API in local development.</summary>
    public const string DefaultBaseUrl = "https://localhost:7071/";

    /// <summary>
    /// Absolute base URL for the API, including trailing slash (e.g. <c>https://api.example.com/</c>).
    /// Relative endpoint paths (<c>api/auth/me</c>) are appended to this.
    /// </summary>
    public string BaseUrl { get; set; } = DefaultBaseUrl;
}
