using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RajFinancial.Client.App.Services.Auth;
using RajFinancial.Client.App.ViewModels;
using RajFinancial.Client.Core.Services.Auth;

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
        var builder = Host.CreateApplicationBuilder(args);
        ConfigureServices(builder.Services);
        AppHost = builder.Build();
        try
        {
            // Start inside the try so a failing IHostedService doesn't leak the
            // host without a Stop/Dispose. Also wrap StopAsync in try/finally so
            // disposal still runs if StopAsync itself throws.
            AppHost.Start();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            try
            {
                AppHost.StopAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // Don't let a shutdown failure mask the original exception (if
                // any) from the try block — log via Console.Error since
                // ILogger providers may already be shutting down.
                Console.Error.WriteLine($"Host StopAsync failed during shutdown: {ex}");
            }
            try
            {
                // Async dispose so services implementing IAsyncDisposable
                // (e.g., MsalEntraAuthService) get their async cleanup path.
                // IHost itself is IDisposable; cast to IAsyncDisposable when available.
                if (AppHost is IAsyncDisposable asyncDisposable)
                {
                    asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                else
                {
                    AppHost.Dispose();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Host Dispose failed during shutdown: {ex}");
            }
            AppHost = null;
        }
    }

    /// <summary>
    /// Registers desktop-client services with the DI container. Made <c>public</c>
    /// so future test projects can compose an equivalent service graph without
    /// needing <c>InternalsVisibleTo</c>.
    /// </summary>
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IEntraAuthService, MsalEntraAuthService>();
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<MainWindow>();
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
