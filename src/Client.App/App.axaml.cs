using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace RajFinancial.Client.App;

/// <summary>
/// Avalonia application root.
/// </summary>
/// <remarks>
/// Phase 1a scaffold: wires <see cref="MainWindow"/> as the desktop lifetime root and
/// nothing else. View-model resolution, theming, localization, and the navigation shell
/// arrive in Phase 1b.
/// </remarks>
public partial class App : Application
{
    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // FUTURE: plugin host registration — proprietary plugins discovered/loaded here
            //         once the Plan A "future plugin host" seam is built out (Plan A §5).
            //         Today: single in-process MainWindow only.
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
