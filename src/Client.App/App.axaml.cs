using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;

namespace RajFinancial.Client.App;

/// <summary>
/// Avalonia application root.
/// </summary>
/// <remarks>
/// Phase 1a scaffold: wires <see cref="MainWindow"/> as the desktop lifetime root and
/// resolves the view-model via the generic host's DI container. Theming, localization,
/// and the navigation shell arrive in Phase 1b.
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
            var services = Program.AppHost?.Services
                ?? throw new InvalidOperationException(
                    "Generic host not initialized — Program.Main must build the host before " +
                    "the Avalonia lifetime starts.");

            desktop.MainWindow = services.GetRequiredService<MainWindow>();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
