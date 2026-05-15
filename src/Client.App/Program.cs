using Avalonia;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Client.App;

/// <summary>
/// Avalonia desktop client entry point.
/// </summary>
/// <remarks>
/// Phase 1a walking-skeleton scaffold (Plan A §7). Bootstraps a
/// <see cref="IHost"/> for DI/config/logging and then hands control to the Avalonia
/// classic desktop lifetime. The host is exposed as <see cref="AppHost"/> so
/// <see cref="App"/> can resolve services in <c>OnFrameworkInitializationCompleted</c>.
/// </remarks>
internal static class Program
{
    /// <summary>The generic host that owns the DI container, configuration, and logging.</summary>
    public static IHost? AppHost { get; private set; }

    /// <summary>
    /// Avalonia desktop entry point. Must be <c>STAThread</c> for COM interop on Windows.
    /// </summary>
    /// <remarks>
    /// Initialization sequence: build AND start the generic host (DI/config/logging,
    /// including any <see cref="IHostedService"/> registrations such as the OpenTelemetry
    /// hosting service) BEFORE Avalonia enters its lifetime. The host is stopped and
    /// disposed in a <c>finally</c> after the Avalonia lifetime returns so disposable
    /// providers flush on shutdown.
    /// </remarks>
    [STAThread]
    public static int Main(string[] args)
    {
        AppHost = Host.CreateApplicationBuilder(args).Build();
        AppHost.Start();
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            AppHost.StopAsync().GetAwaiter().GetResult();
            AppHost.Dispose();
            AppHost = null;
        }
    }

    /// <summary>
    /// Builds the Avalonia <see cref="AppBuilder"/>. Kept <c>public static</c> so the
    /// Avalonia previewer and design-time tooling can discover it via reflection.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
