using Avalonia.Controls;
using Microsoft.Extensions.Logging;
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
    public MainWindow(MainWindowViewModel viewModel, ILogger<MainWindow> logger) : this()
    {
        DataContext = viewModel;
        // `async void` event handlers swallow exceptions into the synchronization
        // context and can take down the process. Wrap the awaited initialization
        // in a try/catch so any failure is logged and surfaced via StatusMessage
        // rather than crashing the app on startup.
        Opened += async (_, _) =>
        {
            try
            {
                await viewModel.InitializeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogInitializationFailed(logger, ex);
                viewModel.StatusMessage = "Startup failed — see logs";
            }
        };
        Closed += (_, _) => viewModel.Dispose();
    }
}
