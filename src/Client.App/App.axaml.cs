using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Client.App.Services.Theme;

namespace RajFinancial.Client.App;

/// <summary>
/// Avalonia application root.
/// </summary>
/// <remarks>
/// Wires <see cref="MainWindow"/> as the desktop lifetime root, resolved through the
/// generic host's DI container, after applying the user's saved theme.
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

            // Apply the remembered theme (dark on first run) before the window
            // is built, so it never flashes the wrong theme.
            services.GetRequiredService<IThemeService>().ApplySaved();

            desktop.MainWindow = services.GetRequiredService<MainWindow>();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
