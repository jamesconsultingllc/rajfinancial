// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// Represents a single entry in the left-rail navigation, binding a localized
/// label and accessibility name to the view-model whose view should be displayed
/// in the SplitView content area when this item is selected.
/// </summary>
/// <remarks>
/// We avoid coupling to a specific view type here — the application's
/// DataTemplate-based view locator resolves the view from the view-model type
/// at render time. This keeps <see cref="MainWindowViewModel"/> purely
/// view-model-aware and lets tests run without an Avalonia AppBuilder.
/// </remarks>
public sealed partial class NavigationItem(string label, ObservableObject viewModel) : ObservableObject
{
    /// <summary>Display label shown in the navigation rail.</summary>
    public string Label { get; } = label;

    /// <summary>View-model whose view occupies the SplitView content area when this item is selected.</summary>
    public ObservableObject ViewModel { get; } = viewModel;
}
