using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Configuration;

/// <summary>Startup checks on where the host runs and which environment it claims to be.</summary>
internal static class HostEnvironmentGuard
{
    /// <summary>
    ///     Refuses to start when the host is in Development on Azure App Service. The check reads the
    ///     resolved host environment because <c>DOTNET_ENVIRONMENT</c> overrides
    ///     <c>AZURE_FUNCTIONS_ENVIRONMENT</c>.
    /// </summary>
    internal static void RefuseDevelopmentOnAppService(
        IHostEnvironment environment,
        string? websiteSiteName,
        TextWriter error)
    {
        if (!environment.IsDevelopment() || string.IsNullOrEmpty(websiteSiteName))
            return;

        var message =
            $"The host environment is Development while {EnvironmentVariableNames.WebsiteSiteName} is set " +
            $"(running on Azure App Service). Check the {EnvironmentVariableNames.DotnetEnvironment} and " +
            $"{ConfigurationKeys.AzureFunctionsEnvironment} app settings.";
        error.WriteLine($"FATAL: {message}");
        throw new InvalidOperationException($"Refusing to start: {message}");
    }
}
