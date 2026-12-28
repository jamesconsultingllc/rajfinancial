using Microsoft.Extensions.Configuration;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Tools.Assets;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Settings of the MCP endpoint (<c>Mcp:*</c>). It is off unless <c>Mcp:Enabled</c> is <c>true</c>,
///     and turning it on with a missing or unusable setting stops the host. Messages name settings,
///     never their values.
/// </summary>
internal sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>The one scope this endpoint accepts, as the token's <c>scp</c> carries it.</summary>
    public const string Scope = "Assets.Read";

    private const string PATH_SUFFIX = "/api/mcp";

    private McpOptions()
    {
    }

    /// <summary>Public URL of the endpoint; never taken from request headers.</summary>
    public required string ResourceUrl { get; init; }

    public required string AuthorizationServer { get; init; }

    public required string Issuer { get; init; }

    /// <summary>
    ///     The directory that owns the user IDs (<c>EntraExternalId:TenantId</c>); a token must be of it.
    /// </summary>
    public required Guid TenantId { get; init; }

    /// <summary>Discovery document that holds the issuer's signing keys.</summary>
    public required string MetadataAddress { get; init; }

    public required string Audience { get; init; }

    public required IReadOnlySet<string> AllowedClientIds { get; init; }

    /// <summary>Browser origins that may call. Empty refuses every <c>Origin</c>.</summary>
    public required IReadOnlySet<string> AllowedOrigins { get; init; }

    /// <summary>The canonical host, and any further host name the function sees behind a proxy.</summary>
    public required IReadOnlySet<string> AllowedHosts { get; init; }

    public required int RequestsPerMinute { get; init; }

    public required int RequestsPerHour { get; init; }

    public required TimeSpan Timeout { get; init; }

    public required int MaxRequestBodyBytes { get; init; }

    /// <summary>The scope as a client asks the authorization server for it.</summary>
    public string RequestedScope => $"{ResourceUrl}/{Scope}";

    public string MetadataUrl => $"{ResourceUrl}/.well-known/oauth-protected-resource";

    public static bool IsEnabled(IConfiguration configuration)
    {
        var setting = configuration.GetSection($"{SectionName}:Enabled");
        return !setting.GetChildren().Any() && bool.TryParse(setting.Value, out var enabled) && enabled;
    }

    public static McpOptions Read(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var resource = HttpsUrl(section, "ResourceUrl");
        if (resource.Query.Length > 0 || resource.Fragment.Length > 0 || resource.UserInfo.Length > 0
            || !resource.AbsolutePath.EndsWith(PATH_SUFFIX, StringComparison.Ordinal))
        {
            throw Invalid("ResourceUrl", $"must be an https URL whose path ends in {PATH_SUFFIX}, with nothing after it");
        }

        var audience = Required(section, "Audience");
        // The API's own token check ignores a trailing slash, so it does not set two audiences apart.
        var apiAudiences = configuration.GetSection($"{EntraExternalIdOptions.SectionName}:ValidAudiences")
            .GetChildren().Select(child => child.Value)
            .Append(configuration[$"{EntraExternalIdOptions.SectionName}:ClientId"])
            .Select(value => value?.TrimEnd('/'));
        if (apiAudiences.Contains(audience.TrimEnd('/'), StringComparer.OrdinalIgnoreCase))
        {
            throw Invalid("Audience", "must not be an audience of the API itself");
        }

        if (!Guid.TryParse(configuration[$"{EntraExternalIdOptions.SectionName}:TenantId"], out var tenant)
            || tenant == Guid.Empty)
        {
            throw new InvalidOperationException(
                $"{SectionName}:Enabled needs {EntraExternalIdOptions.SectionName}:TenantId to be the directory's ID.");
        }

        var clients = List(section, "AllowedClientIds");
        if (clients.Count == 0)
        {
            throw Invalid("AllowedClientIds", "must list at least one client");
        }

        var origins = List(section, "AllowedOrigins");
        if (origins.Any(origin => !IsOrigin(origin)))
        {
            throw Invalid("AllowedOrigins", "must hold origins only: scheme, host and port");
        }

        if (!AssetAiToolsRegistration.IsEnabled(configuration))
        {
            throw new InvalidOperationException(
                $"{SectionName}:Enabled needs the asset tools: {AssetAiToolsRegistration.EnabledKey} must be true.");
        }

        var hosts = List(section, "AllowedHosts");
        hosts.Add(resource.Authority);

        return new McpOptions
        {
            ResourceUrl = section["ResourceUrl"]!,
            AuthorizationServer = HttpsUrl(section, "AuthorizationServer").OriginalString,
            Issuer = Required(section, "Issuer"),
            TenantId = tenant,
            MetadataAddress = HttpsUrl(section, "MetadataAddress").OriginalString,
            Audience = audience,
            AllowedClientIds = clients.ToHashSet(StringComparer.Ordinal),
            AllowedOrigins = origins.ToHashSet(StringComparer.OrdinalIgnoreCase),
            AllowedHosts = hosts.ToHashSet(StringComparer.OrdinalIgnoreCase),
            RequestsPerMinute = Number(section, "RequestsPerMinute", 30, 600),
            RequestsPerHour = Number(section, "RequestsPerHour", 300, 10_000),
            // Static Web Apps gives up on a proxied request after 45 seconds.
            Timeout = TimeSpan.FromSeconds(Number(section, "TimeoutSeconds", 30, 40)),
            MaxRequestBodyBytes = Number(section, "MaxRequestBodyBytes", 64 * 1024, 1024 * 1024),
        };
    }

    private static InvalidOperationException Invalid(string key, string rule) =>
        new($"{SectionName}:{key} {rule}.");

    private static string Required(IConfiguration section, string key)
    {
        var value = section[key];
        return string.IsNullOrWhiteSpace(value) ? throw Invalid(key, "must be set") : value;
    }

    private static Uri HttpsUrl(IConfiguration section, string key) =>
        Uri.TryCreate(Required(section, key), UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            ? url
            : throw Invalid(key, "must be an absolute https URL");

    private static List<string> List(IConfiguration section, string key)
    {
        var values = section.GetSection(key).GetChildren().Select(child => child.Value).ToList();
        return values.Any(string.IsNullOrWhiteSpace)
            ? throw Invalid(key, "must not hold an empty entry")
            : values.ConvertAll(value => value!);
    }

    private static bool IsOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp)
        && string.Equals(url.GetLeftPart(UriPartial.Authority), value, StringComparison.OrdinalIgnoreCase);

    private static int Number(IConfiguration section, string key, int fallback, int maximum)
    {
        var value = section[key];
        if (value is null)
        {
            return fallback;
        }

        return int.TryParse(value, out var number) && number > 0 && number <= maximum
            ? number
            : throw Invalid(key, $"must be a whole number from 1 to {maximum}");
    }
}
