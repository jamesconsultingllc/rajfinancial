using Avalonia.Controls;
using RajFinancial.Client.App.ViewModels;

namespace RajFinancial.Client.App;

/// <summary>
/// Application root window. Phase 1a placeholder — the real navigation shell
/// (sidebar, top bar, content host) ships in Phase 1b.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Initializes a new instance of <see cref="MainWindow"/>.</summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Convenience constructor used by the DI container so the view-model is
    /// resolved alongside the window.
    /// </summary>
    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Opened += async (_, _) => await viewModel.InitializeAsync().ConfigureAwait(false);
        Closed += (_, _) => viewModel.Dispose();
    }
}
