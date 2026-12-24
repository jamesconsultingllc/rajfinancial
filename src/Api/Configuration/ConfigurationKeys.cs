namespace RajFinancial.Api.Configuration;

/// <summary>
///     Canonical names of configuration keys read by the API at startup or at runtime.
/// </summary>
/// <remarks>
///     Centralising these avoids duplicated string literals across
///     <see cref="RajFinancial.Api.HealthChecks.ConfigHealthCheck"/>, <c>Program.cs</c>,
///     and options binding extensions. See AGENTS.md "No Magic Strings or Numbers".
/// </remarks>
internal static class ConfigurationKeys
{
    internal const string EntraInstance = "EntraExternalId:Instance";
    internal const string EntraTenantId = "EntraExternalId:TenantId";
    internal const string EntraClientId = "EntraExternalId:ClientId";
    internal const string EntraValidAudiences = "EntraExternalId:ValidAudiences";
    internal const string AppRoleClient = "AppRoles:Client";
    internal const string AppRoleAdministrator = "AppRoles:Administrator";
    internal const string AppRoleAdvisor = "AppRoles:Advisor";

    /// <summary>Application Insights connection string used by the OTel Azure Monitor exporter.</summary>
    internal const string ApplicationInsightsConnectionString = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    ///     Functions runtime environment name. Core Tools sets <c>Development</c> locally; Bicep sets
    ///     <c>Dev</c> or <c>Production</c> on deployed apps. Unset means <c>Production</c>. Runtime code
    ///     reads it through <c>IHostEnvironment</c>.
    /// </summary>
    internal const string AzureFunctionsEnvironment = "AZURE_FUNCTIONS_ENVIRONMENT";

    /// <summary>
    ///     Outside Development, whether responses default to MemoryPack. Defaults to <c>true</c>.
    /// </summary>
    internal const string SerializationUseMemoryPackInProduction = "Serialization:UseMemoryPackInProduction";

    /// <summary>
    ///     Development-only opt-in: when <c>true</c>, a request whose <c>Accept</c> header contains
    ///     <c>application/x-memorypack</c> and not <c>application/json</c> gets a MemoryPack response.
    ///     Defaults to <c>false</c>. Set it locally as <c>Serialization__PreferMemoryPackInDevelopment</c>
    ///     in <c>local.settings.json</c>. It is ignored unless the host environment is
    ///     <c>Development</c> and <c>WEBSITE_SITE_NAME</c> is unset, so it has no effect in Azure.
    /// </summary>
    internal const string SerializationPreferMemoryPackInDevelopment = "Serialization:PreferMemoryPackInDevelopment";

    /// <summary>
    ///     Canonical placeholder used in appsettings.json to indicate a configuration value
    ///     must be supplied via environment-specific settings. Readiness probes reject values
    ///     equal to this placeholder so production deployments fail fast on missing wiring.
    /// </summary>
    internal const string PlaceholderValue = "<SET-IN-ENVIRONMENT>";
}
