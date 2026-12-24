using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NReco.Logging.File;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Configuration;

/// <summary>
///     Registers OpenTelemetry tracing, metrics, and environment-aware logging for the
///     Azure Functions isolated worker host.
/// </summary>
/// <remarks>
///     Dev: Console exporter + rolling file logger; Azure Monitor disabled to avoid ingestion cost.
///     Staging/Prod: Azure Monitor (Application Insights) via the OpenTelemetry pipeline.
///     Uses <c>UseFunctionsWorkerDefaults()</c> (not AspNetCore instrumentation) because the
///     isolated worker does not run an ASP.NET Core server; host/worker trace correlation is
///     provided by the Functions.Worker.OpenTelemetry package.
///     Sources and meters for every domain listed in <see cref="ObservabilityDomains.All"/>
///     are registered here so domain classes can reference them before this wiring runs.
/// </remarks>
internal static class ObservabilityRegistration
{
    /// <summary>
    ///     Backing array passed to <c>AddSource</c>/<c>AddMeter</c>. Individual names are
    ///     declared as <c>internal const</c> in <see cref="ObservabilityDomains"/> so
    ///     domain classes can reference them without duplicating string literals. Copy
    ///     of the immutable <see cref="ObservabilityDomains.All"/> list — the OTel APIs
    ///     require <c>params string[]</c>.
    /// </summary>
    private static readonly string[] DomainSources = [.. ObservabilityDomains.All];

    /// <summary>
    ///     Adds OpenTelemetry tracing + metrics and environment-aware logging to the DI container.
    /// </summary>
    /// <param name="services">The application service collection.</param>
    /// <param name="env">The hosting environment used to gate Dev-only providers.</param>
    /// <param name="configuration">
    ///     Configuration source used to validate the Azure Monitor connection string at startup
    ///     (non-Dev environments only) so a missing value fails host boot loudly instead of
    ///     silently producing zero telemetry.
    /// </param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    internal static IServiceCollection AddApplicationObservability(
        this IServiceCollection services,
        IHostEnvironment env,
        IConfiguration configuration)
    {
        // Register the cross-cutting ActivityListener once, before any
        // ActivitySource-emitted activity starts. Idempotent.
        CrossCuttingActivityEnricher.Register();

        // The OpenAI SDK's own tracing records exception messages. The switch wins over the
        // OPENAI_EXPERIMENTAL_ENABLE_OPEN_TELEMETRY environment variable.
        AppContext.SetSwitch("OpenAI.Experimental.EnableOpenTelemetry", false);

        ConfigureFileLogging(services, env);
        ConfigureOpenTelemetry(services, env, configuration);
        RedactLoggedExceptions(services);
        return services;
    }

    // Replaces the factory every ILogger comes from, so no log call has to remember to redact.
    private static void RedactLoggedExceptions(IServiceCollection services)
    {
        services.AddLogging();
        services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(provider => new RedactingLoggerFactory(
            new LoggerFactory(
                provider.GetServices<ILoggerProvider>(),
                provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>(),
                provider.GetService<IOptions<LoggerFactoryOptions>>(),
                provider.GetService<IExternalScopeProvider>()))));
    }

    private static void ConfigureFileLogging(IServiceCollection services, IHostEnvironment env)
    {
        var directory = DevelopmentLogPath.ResolveDirectory(env, File.Exists);
        if (directory is null)
            return;

        services.AddLogging(logging =>
        {
            string CurrentPath() => DevelopmentLogPath.ForDate(directory, DateTime.Now);

            logging.AddFile(CurrentPath(), options =>
            {
                // NReco evaluates this on each write, including after local midnight.
                options.FormatLogFileName = _ => CurrentPath();
                options.MaxRollingFiles = ObservabilityConstants.MaxRollingFiles;
                options.FileSizeLimitBytes = ObservabilityConstants.FileSizeLimitBytes;
            });
        });
    }

    private static void ConfigureOpenTelemetry(
        IServiceCollection services,
        IHostEnvironment env,
        IConfiguration configuration)
    {
        var otelBuilder = services.AddOpenTelemetry();

        otelBuilder.WithTracing(tracing =>
        {
            tracing
                // First, so every exporter sees the span after it.
                .AddProcessor(provider => new SpanTextRedactionProcessor(
                    provider.GetRequiredService<ILogger<SpanTextRedactionProcessor>>()))
                .AddHttpClientInstrumentation()
                .AddEntityFrameworkCoreInstrumentation()
                .AddSource(DomainSources);

            if (env.IsDevelopment())
            {
                // Dev: sample everything so local debugging sees every span.
                tracing.AddConsoleExporter();
            }
            else
            {
                // Non-Dev: 10% parent-based sampling keeps Azure Monitor ingestion cost
                // predictable while preserving trace coherency (all spans in a given
                // request are kept or dropped together via ParentBased). Tune ratio as
                // traffic grows; override via a ParentBasedSampler configured from
                // App Settings if needed.
                tracing.SetSampler(new ParentBasedSampler(
                    new TraceIdRatioBasedSampler(ObservabilityConstants.DefaultTraceSampleRatio)));
            }
        });

        otelBuilder.WithMetrics(metrics =>
        {
            metrics
                .AddHttpClientInstrumentation()
                .AddMeter(DomainSources);

            if (env.IsDevelopment())
                metrics.AddConsoleExporter();
        });

        // Functions host ↔ worker trace correlation + log bridging (required before exporter).
        otelBuilder.UseFunctionsWorkerDefaults();

        // Azure Monitor exporter — non-Dev only. Reads APPLICATIONINSIGHTS_CONNECTION_STRING
        // from App Settings (Azure) or environment variable (local non-Dev). We validate it
        // here so a misconfigured deployment fails boot with a clear error rather than
        // running "healthy" while emitting zero telemetry.
        if (!env.IsDevelopment())
        {
            var connectionString = configuration[ConfigurationKeys.ApplicationInsightsConnectionString];
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"{ConfigurationKeys.ApplicationInsightsConnectionString} is required in " +
                    $"'{env.EnvironmentName}' but is missing or empty. Set it in App Settings " +
                    "(Azure) or the environment before starting the host.");
            }

            // Live metrics reads every ended span, also one the redaction processor holds back.
            otelBuilder.UseAzureMonitorExporter(options => options.EnableLiveMetrics = false);
        }
    }
}
