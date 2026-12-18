// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// View-model for the Dashboard tab. Phase 1b: greets the signed-in user.
/// </summary>
/// <remarks>
/// Held as the default selected nav item. <see cref="DisplayName"/> is pushed
/// down from the shell whenever auth state changes so the dashboard doesn't
/// have to subscribe to <see cref="Services.Auth.IEntraAuthService"/> directly —
/// keeping it ignorant of authentication concerns.
/// </remarks>
public sealed partial class DashboardViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Greeting))]
    private string displayName = string.Empty;

    /// <summary>
    /// Page heading, matching the web dashboard: "Welcome back, {name}", or
    /// just "Welcome back" while signed out.
    /// </summary>
    public string Greeting => string.IsNullOrWhiteSpace(DisplayName)
        ? "Welcome back"
        : $"Welcome back, {DisplayName}";
}
