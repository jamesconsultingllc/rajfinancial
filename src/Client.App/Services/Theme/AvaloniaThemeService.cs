// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Services.Theme;

using Avalonia;
using Avalonia.Styling;
using RajFinancial.Client.App.Services.Settings;

/// <summary>
/// <see cref="IThemeService"/> that sets <see cref="Application.RequestedThemeVariant"/>
/// and persists the choice through <see cref="IDesktopSettingsStore"/>.
/// </summary>
public sealed class AvaloniaThemeService(IDesktopSettingsStore settings) : IThemeService
{
    /// <inheritdoc />
    public bool IsDark => Application.Current?.ActualThemeVariant != ThemeVariant.Light;

    /// <inheritdoc />
    public void ApplySaved() => Apply(settings.Current.Theme);

    /// <inheritdoc />
    public void Toggle()
    {
        var next = IsDark ? DesktopSettings.LightTheme : DesktopSettings.DarkTheme;
        Apply(next);
        settings.Update(s => s with { Theme = next });
    }

    private static void Apply(string theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme == DesktopSettings.LightTheme
                ? ThemeVariant.Light
                : ThemeVariant.Dark;
        }
    }
}
