using Microsoft.Extensions.Configuration;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Changes in-memory configuration values and reloads the configuration, as a reloadable source would, so
/// options monitors bind and validate the new values. No file, environment variable or network is involved.
/// </summary>
internal static class ConfigurationReload
{
    /// <summary>Sets <paramref name="values"/> (a null value removes the setting's value) and reloads.</summary>
    /// <param name="configuration">The configuration registered with the provider under test.</param>
    /// <param name="values">Keys and values to set before the reload.</param>
    public static void Apply(IConfiguration configuration, params (string Key, string? Value)[] values)
    {
        var root = configuration as IConfigurationRoot
            ?? throw new InvalidOperationException("The registered configuration must be an IConfigurationRoot to reload it.");
        foreach (var (key, value) in values)
            root[key] = value;
        root.Reload();
    }
}
