// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Services.Theme;

/// <summary>
/// Owns the app's light/dark theme. Kept free of Avalonia types so view-models
/// can depend on it and be tested without an Avalonia application.
/// </summary>
public interface IThemeService
{
    /// <summary>Whether the dark theme is active.</summary>
    bool IsDark { get; }

    /// <summary>Applies the saved theme (dark on first run). Call once at startup.</summary>
    void ApplySaved();

    /// <summary>Switches between light and dark and remembers the choice.</summary>
    void Toggle();
}
