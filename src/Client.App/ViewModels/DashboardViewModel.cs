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
    private string displayName = string.Empty;
}
