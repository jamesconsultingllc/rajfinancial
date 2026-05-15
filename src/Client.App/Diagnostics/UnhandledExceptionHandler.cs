using Microsoft.Extensions.Logging;

namespace RajFinancial.Client.App.Diagnostics;

/// <summary>
/// Process-wide unhandled exception sink. Wires
/// <see cref="AppDomain.UnhandledException"/> and
/// <see cref="TaskScheduler.UnobservedTaskException"/> to the host's logger so
/// crashes leave a structured breadcrumb before the runtime tears the process down.
/// </summary>
/// <remarks>
/// <para>
/// Phase 1a completion scope: log-only. A future PR registers a Sentry / Application
/// Insights sink so crashes show up on the dashboard alongside server-side errors.
/// </para>
/// <para>
/// EventId range 40300-40399 inside the Client.App reservation. Observability domain
/// <c>RajFinancial.Client.Process</c> (see
/// <see cref="RajFinancial.Client.Core.Configuration.ClientObservabilityDomains.Process"/>).
/// </para>
/// </remarks>
public sealed partial class UnhandledExceptionHandler
{
    private readonly ILogger<UnhandledExceptionHandler> logger;
    private int attached;

    /// <summary>Creates a new <see cref="UnhandledExceptionHandler"/>.</summary>
    public UnhandledExceptionHandler(ILogger<UnhandledExceptionHandler> logger)
    {
        this.logger = logger;
    }

    /// <summary>
    /// Attach the handlers to the supplied <paramref name="appDomain"/> and the static
    /// <see cref="TaskScheduler.UnobservedTaskException"/> event. Idempotent — calling
    /// twice is a no-op on subsequent calls.
    /// </summary>
    public void Attach(AppDomain appDomain)
    {
        ArgumentNullException.ThrowIfNull(appDomain);
        if (Interlocked.Exchange(ref attached, 1) == 1) return;

        appDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    /// <summary>
    /// Detach handlers. Safe to call from shutdown so the static
    /// <see cref="TaskScheduler.UnobservedTaskException"/> event does not retain a
    /// reference to this instance past container disposal.
    /// </summary>
    public void Detach(AppDomain appDomain)
    {
        ArgumentNullException.ThrowIfNull(appDomain);
        if (Interlocked.Exchange(ref attached, 0) == 0) return;

        appDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        LogAppDomainUnhandled(ex, e.IsTerminating);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogUnobservedTaskException(e.Exception);
        // Mark observed so the runtime doesn't escalate to a process tear-down on
        // older runtimes. .NET 10's default is no-escalate, but explicit Observed()
        // keeps behavior consistent across hosts and is recommended in MS docs.
        e.SetObserved();
    }

    [LoggerMessage(EventId = 40300, Level = LogLevel.Critical,
        Message = "Unhandled exception in AppDomain (terminating={IsTerminating})")]
    private partial void LogAppDomainUnhandled(Exception? ex, bool isTerminating);

    [LoggerMessage(EventId = 40301, Level = LogLevel.Error,
        Message = "Unobserved task exception")]
    private partial void LogUnobservedTaskException(Exception ex);
}
