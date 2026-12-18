using Avalonia;
using Avalonia.Controls;
using System.ComponentModel;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.App.Services.Settings;
using RajFinancial.Client.App.ViewModels;
using RajFinancial.Client.App.Views;

namespace RajFinancial.Client.App;

/// <summary>
/// Application root window: custom title bar, collapsible sidebar, top bar and
/// content host (see the notes at the top of MainWindow.axaml). Remembers its
/// size, position and maximized state between runs, and lays out the dockable
/// Ask panel.
/// </summary>
public partial class MainWindow : Window
{
    private const double MinAskPanelWidth = 320;
    private const double MinAskPanelHeight = 200;
    private const double MinPageWidth = 360;
    private const double MinPageHeight = 160;
    private const double SplitterThickness = 5;

    private IDesktopSettingsStore? settingsStore;

    /// <summary>Initializes a new instance of <see cref="MainWindow"/>.</summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Convenience constructor used by the DI container so the view-model is
    /// resolved alongside the window.
    /// </summary>
    public MainWindow(
        MainWindowViewModel viewModel,
        IDesktopSettingsStore settingsStore,
        ILogger<MainWindow> logger) : this()
    {
        DataContext = viewModel;
        this.settingsStore = settingsStore;
        RestorePlacement(settingsStore.Current);
        ApplyAskPanelLayout(viewModel);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AskSplitter.DragCompleted += (_, _) => SaveAskPanelSize(viewModel);
        Closing += (_, _) => SavePlacement(settingsStore);
        // `async void` event handlers swallow exceptions into the synchronization
        // context and can take down the process. Wrap the awaited initialization
        // in a try/catch so any failure is logged and surfaced via StatusMessage
        // rather than crashing the app on startup.
        Opened += async (_, _) =>
        {
            try
            {
                // Intentionally do NOT use ConfigureAwait(false) here — both the
                // try/catch continuation and the `viewModel.StatusMessage` set in
                // the catch block touch Avalonia bindable properties and must run
                // on the UI thread. The Opened event already fires on UIThread, so
                // omitting ConfigureAwait keeps the SynchronizationContext.
                await viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                LogInitializationFailed(logger, ex);
                viewModel.StatusMessage = "Startup failed — see logs";
            }
        };
        Closed += (_, _) => viewModel.Dispose();
    }

    /// <summary>
    /// Puts the window back where it was last closed — but only if that spot is
    /// still on a connected screen, so an unplugged monitor can't strand it.
    /// </summary>
    private void RestorePlacement(DesktopSettings settings)
    {
        if (settings.WindowBounds is { } b && b.Width >= MinWidth && b.Height >= MinHeight)
        {
            var saved = new PixelRect(b.X, b.Y, (int)b.Width, (int)b.Height);
            var onScreen = Screens.All.Any(screen => screen.WorkingArea.Intersects(saved));
            Width = b.Width;
            Height = b.Height;
            if (onScreen)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint(b.X, b.Y);
            }
        }

        if (settings.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// Records the window's placement. While maximized only the flag is saved,
    /// keeping the last normal bounds to restore to.
    /// </summary>
    private void SavePlacement(IDesktopSettingsStore settingsStore)
    {
        var isMaximized = WindowState == WindowState.Maximized;
        var bounds = WindowState == WindowState.Normal
            ? new WindowBounds(Position.X, Position.Y, Width, Height)
            : null;

        settingsStore.Update(s => s with
        {
            IsMaximized = isMaximized,
            WindowBounds = bounds ?? s.WindowBounds,
        });
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainWindowViewModel vm ||
            e.PropertyName is not (nameof(MainWindowViewModel.IsAskPanelOpen) or nameof(MainWindowViewModel.AskPanelDock)))
        {
            return;
        }

        ApplyAskPanelLayout(vm);
        if (vm.IsAskPanelOpen)
        {
            // Wait for the panel to be laid out before moving focus into it.
            Dispatcher.UIThread.Post(
                () => AskHost.GetVisualDescendants().OfType<AskView>().FirstOrDefault()?.FocusQuestion(),
                DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// Arranges the work area for the Ask panel: page only when closed;
    /// page | splitter | panel when docked right; page / splitter / panel when
    /// docked at the bottom. The panel starts at its remembered size.
    /// </summary>
    private void ApplyAskPanelLayout(MainWindowViewModel vm)
    {
        var saved = settingsStore?.Current ?? DesktopSettings.Default;

        WorkArea.ColumnDefinitions.Clear();
        WorkArea.RowDefinitions.Clear();
        foreach (var child in new Control[] { PageHost, AskSplitter, AskPanel })
        {
            Grid.SetColumn(child, 0);
            Grid.SetRow(child, 0);
        }

        if (!vm.IsAskPanelOpen)
        {
            return;
        }

        if (vm.IsAskDockedBottom)
        {
            WorkArea.RowDefinitions.Add(new RowDefinition(GridLength.Star) { MinHeight = MinPageHeight });
            WorkArea.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            WorkArea.RowDefinitions.Add(new RowDefinition(new GridLength(Math.Max(saved.AskPanelHeight, MinAskPanelHeight)))
            {
                MinHeight = MinAskPanelHeight,
            });
            Grid.SetRow(AskSplitter, 1);
            Grid.SetRow(AskPanel, 2);
            AskSplitter.ResizeDirection = GridResizeDirection.Rows;
            AskSplitter.Width = double.NaN;
            AskSplitter.Height = SplitterThickness;
            AskSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            AskSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            AskSplitter.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
            AskPanel.BorderThickness = new Thickness(0, 1, 0, 0);
        }
        else
        {
            WorkArea.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star) { MinWidth = MinPageWidth });
            WorkArea.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            WorkArea.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(saved.AskPanelWidth, MinAskPanelWidth)))
            {
                MinWidth = MinAskPanelWidth,
            });
            Grid.SetColumn(AskSplitter, 1);
            Grid.SetColumn(AskPanel, 2);
            AskSplitter.ResizeDirection = GridResizeDirection.Columns;
            AskSplitter.Width = SplitterThickness;
            AskSplitter.Height = double.NaN;
            AskSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            AskSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            AskSplitter.Cursor = new Cursor(StandardCursorType.SizeWestEast);
            AskPanel.BorderThickness = new Thickness(1, 0, 0, 0);
        }
    }

    /// <summary>Remembers the panel size after the user drags the splitter.</summary>
    private void SaveAskPanelSize(MainWindowViewModel vm)
    {
        if (settingsStore is null)
        {
            return;
        }

        if (vm.IsAskDockedBottom && WorkArea.RowDefinitions.Count == 3)
        {
            var height = Math.Round(WorkArea.RowDefinitions[2].ActualHeight);
            settingsStore.Update(s => s with { AskPanelHeight = height });
        }
        else if (vm.IsAskDockedRight && WorkArea.ColumnDefinitions.Count == 3)
        {
            var width = Math.Round(WorkArea.ColumnDefinitions[2].ActualWidth);
            settingsStore.Update(s => s with { AskPanelWidth = width });
        }
    }
}
