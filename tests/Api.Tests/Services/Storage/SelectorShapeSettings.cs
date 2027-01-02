namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Writes a <see cref="SelectorShape"/> for a selector key into test settings.</summary>
internal static class SelectorShapeSettings
{
    /// <summary>
    /// Sets <paramref name="key"/> in <paramref name="settings"/> to the given shape. Child keys carry
    /// the inert marker, so any echo of them would show in diagnostics.
    /// </summary>
    public static void Apply(IDictionary<string, string?> settings, string key, SelectorShape shape)
    {
        ArgumentNullException.ThrowIfNull(settings);
        switch (shape)
        {
            case SelectorShape.ExplicitNull:
                settings[key] = null;
                break;
            case SelectorShape.ChildKeysOnly:
                settings[key + StorageConfigurationKeys.ModeChildSuffix] = SyntheticTokenCredential.InertMarker;
                break;
            case SelectorShape.ValueWithChildKeys:
                settings[key] = StorageAuthenticationModes.ConnectionString;
                settings[key + StorageConfigurationKeys.ModeChildSuffix] = SyntheticTokenCredential.InertMarker;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown selector shape.");
        }
    }
}
