// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Services.Settings;

/// <summary>
/// Per-user desktop preferences that survive restarts: theme, window placement
/// and sidebar state. Holds no account or financial data.
/// </summary>
/// <param name="Theme"><c>"Dark"</c> (default) or <c>"Light"</c>.</param>
/// <param name="WindowBounds">Last normal (non-maximized) window placement, or <see langword="null"/> on first run.</param>
/// <param name="IsMaximized">Whether the window was maximized when it closed.</param>
/// <param name="IsSidebarCollapsed">Whether the user collapsed the sidebar to its icon rail.</param>
/// <param name="IsAskPanelOpen">Whether the Ask chat panel is open.</param>
/// <param name="AskPanelDock">Where the Ask panel is docked: <c>"Right"</c> (default) or <c>"Bottom"</c>.</param>
/// <param name="AskPanelWidth">Ask panel width when docked right.</param>
/// <param name="AskPanelHeight">Ask panel height when docked at the bottom.</param>
public sealed record DesktopSettings(
    string Theme = DesktopSettings.DarkTheme,
    WindowBounds? WindowBounds = null,
    bool IsMaximized = false,
    bool IsSidebarCollapsed = false,
    bool IsAskPanelOpen = false,
    string AskPanelDock = DesktopSettings.DockRight,
    double AskPanelWidth = DesktopSettings.DefaultAskPanelWidth,
    double AskPanelHeight = DesktopSettings.DefaultAskPanelHeight)
{
    /// <summary>Value of <see cref="AskPanelDock"/> for docking on the right.</summary>
    public const string DockRight = "Right";

    /// <summary>Value of <see cref="AskPanelDock"/> for docking along the bottom.</summary>
    public const string DockBottom = "Bottom";

    /// <summary>Default Ask panel width (right dock).</summary>
    public const double DefaultAskPanelWidth = 420;

    /// <summary>Default Ask panel height (bottom dock).</summary>
    public const double DefaultAskPanelHeight = 320;

    /// <summary>Value of <see cref="Theme"/> for the dark theme.</summary>
    public const string DarkTheme = "Dark";

    /// <summary>Value of <see cref="Theme"/> for the light theme.</summary>
    public const string LightTheme = "Light";

    /// <summary>Settings used on first run or when the saved file can't be read.</summary>
    public static DesktopSettings Default { get; } = new();
}

/// <summary>Window position and size in device-independent pixels (position in screen pixels).</summary>
public sealed record WindowBounds(int X, int Y, double Width, double Height);
