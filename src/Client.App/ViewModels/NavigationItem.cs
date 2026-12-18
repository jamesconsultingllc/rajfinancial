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
public sealed partial class NavigationItem(string label, string iconKey, string shortcut, ObservableObject viewModel) : ObservableObject
{
    /// <summary>Display label shown in the navigation rail.</summary>
    public string Label { get; } = label;

    /// <summary>
    /// Resource key of the item's Lucide icon geometry (see <c>Styles/Icons.axaml</c>),
    /// kept as a string so the view-model stays free of Avalonia media types.
    /// </summary>
    public string IconKey { get; } = iconKey;

    /// <summary>Keyboard shortcut that selects this item, e.g. <c>"Ctrl+1"</c>.</summary>
    public string Shortcut { get; } = shortcut;

    /// <summary>Tooltip text: the label plus its shortcut, e.g. <c>"Dashboard (Ctrl+1)"</c>.</summary>
    public string ToolTip => $"{Label} ({Shortcut})";

    /// <summary>View-model whose view occupies the SplitView content area when this item is selected.</summary>
    public ObservableObject ViewModel { get; } = viewModel;
}
