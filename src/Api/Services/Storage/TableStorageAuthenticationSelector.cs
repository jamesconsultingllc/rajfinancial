using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Detects Table Storage settings whose configuration shape the binder would not report by setting
/// name (AB#674): an authentication selector that is present but not a single value (an explicit
/// null, or a section with child keys), for which the binder leaves the <c>ConnectionString</c>
/// default without calling the type converter; and an endpoint given as a section with child keys,
/// for which the binder either throws a type error that does not name the setting (child keys only)
/// or reads the key's own value and drops the children (value and child keys).
/// </summary>
internal static class TableStorageAuthenticationSelector
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="key"/> exists in
    /// <paramref name="configuration"/> but has no value or has child keys. An absent key returns
    /// <see langword="false"/>, so the legacy default still applies.
    /// </summary>
    /// <param name="configuration">The configuration the options are bound from.</param>
    /// <param name="key">Full configuration key of the selector, for example <c>RateLimit:StorageAuthentication</c>.</param>
    public static bool IsPresentButNotAValue(IConfiguration configuration, string key) =>
        Find(configuration, key) is { } selector && (selector.Value is null || selector.GetChildren().Any());

    /// <summary>
    /// Throws an <see cref="OptionsValidationException"/>, which startup validation reports like any
    /// other failure, when the endpoint <paramref name="key"/> has child keys. Registered to run
    /// before binding, so every section shape fails with the same key-only message. An explicit null
    /// or empty endpoint is an unset endpoint and is left to <see cref="TableStorageAuthenticationRules"/>.
    /// </summary>
    /// <typeparam name="TOptions">The options type being configured.</typeparam>
    /// <param name="configuration">The configuration the options are bound from.</param>
    /// <param name="key">Full configuration key of the endpoint, for example <c>RateLimit:StorageTableServiceUri</c>.</param>
    public static void RejectSectionShapedEndpoint<TOptions>(IConfiguration configuration, string key)
    {
        if (Find(configuration, key) is { } endpoint && endpoint.GetChildren().Any())
        {
            throw new OptionsValidationException(
                Options.DefaultName,
                typeof(TOptions),
                [$"{key} must be a single value, not a section with child keys. {TableStorageAuthenticationRules.ValueNotShown}"]);
        }
    }

    private static IConfigurationSection? Find(IConfiguration configuration, string key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var parentPath = ConfigurationPath.GetParentPath(key);
        var parent = parentPath is null ? configuration : configuration.GetSection(parentPath);
        var name = ConfigurationPath.GetSectionKey(key);
        return parent.GetChildren()
            .FirstOrDefault(child => string.Equals(child.Key, name, StringComparison.OrdinalIgnoreCase));
    }
}
