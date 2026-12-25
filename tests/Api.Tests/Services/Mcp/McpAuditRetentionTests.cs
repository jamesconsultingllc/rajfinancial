using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.Exporter;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Mcp;
using Xunit;

namespace RajFinancial.Api.Tests.Services.Mcp;

/// <summary>
///     What the production settings keep, with the logging set up as <c>Program.cs</c> sets it up.
///     The exporter is pointed at a closed local port, so nothing leaves the machine.
/// </summary>
public sealed class McpAuditRetentionTests
{
    private static readonly string Audit = typeof(McpToolAudit).FullName!;

    [Fact]
    public void Production_keeps_an_information_line_for_the_tool_call_audit_alone()
    {
        var exported = new ExportedCategories();
        using var host = ProductionHost(exported);
        var factory = host.Services.GetRequiredService<ILoggerFactory>();
        using var unsampled = new Activity("request").Start();
        unsampled.ActivityTraceFlags = ActivityTraceFlags.None;
        string[] others =
        [
            typeof(McpRefusalLog).FullName!,
            typeof(McpTokenValidator).FullName!,
            typeof(ObservabilityRegistration).FullName!,
            "Microsoft.Hosting.Lifetime",
            "Other",
        ];

        var audit = factory.CreateLogger(Audit);
        audit.IsEnabled(LogLevel.Information).Should().BeTrue();
        audit.IsEnabled(LogLevel.Debug).Should().BeFalse();
        foreach (var category in others)
        {
            factory.CreateLogger(category).IsEnabled(LogLevel.Information).Should().BeFalse(category);
        }

        audit.Log(LogLevel.Information, new EventId(5600), "call", null, (state, _) => state);

        exported.Categories.Should().Equal(Audit);
    }

    private static IHost ProductionHost(ExportedCategories exported)
    {
        var builder = FunctionsApplication.CreateBuilder([]);
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Production.json"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                    "InstrumentationKey=00000000-0000-0000-0000-000000000000;"
                    + "IngestionEndpoint=http://127.0.0.1:1/;LiveEndpoint=http://127.0.0.1:1/",
            });
        var environment = Moq.Mock.Of<IHostEnvironment>(e =>
            e.EnvironmentName == Environments.Production && e.ContentRootPath == AppContext.BaseDirectory);
        builder.Services.AddApplicationObservability(environment, builder.Configuration);
        builder.Services.Configure<AzureMonitorExporterOptions>(o => o.DisableOfflineStorage = true);
        builder.Services.Configure<OpenTelemetryLoggerOptions>(o => o.AddProcessor(exported));
        return builder.Build();
    }

    private sealed class ExportedCategories : BaseProcessor<LogRecord>
    {
        public List<string?> Categories { get; } = [];

        public override void OnEnd(LogRecord data) => Categories.Add(data.CategoryName);
    }
}
