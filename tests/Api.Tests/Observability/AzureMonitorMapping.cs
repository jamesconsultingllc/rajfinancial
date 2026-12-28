using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Azure.Monitor.OpenTelemetry.Exporter;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
///     Runs spans and log records through the Azure Monitor exporter's own mapping and keeps the
///     JSON it would send. Nothing is sent. The mapping is internal to the package, so it is reached
///     by reflection and fails loudly if an upgrade changes it.
/// </summary>
internal sealed class AzureMonitorMapping
{
    private const BindingFlags STATIC = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly ConcurrentQueue<string> items = new();

    public AzureMonitorMapping()
    {
        Spans = new SimpleActivityExportProcessor(new Exporter<Activity>(batch =>
            Keep(Call("TraceHelper", "OtelToAzureMonitorTrace", batch, null, "synthetic-key", 100f))));
        Logs = new SimpleLogRecordExportProcessor(new Exporter<LogRecord>(batch =>
            Keep(Call("LogsHelper", "OtelToAzureMonitorLogs", batch, null, "synthetic-key"))));
    }

    public BaseProcessor<Activity> Spans { get; }

    public BaseProcessor<LogRecord> Logs { get; }

    public IReadOnlyList<string> Items => [.. items];

    public string Text => string.Join('\n', items);

    private static object Call(string type, string method, params object?[] arguments)
    {
        var helper = typeof(AzureMonitorExporterOptions).Assembly.GetType(
            "Azure.Monitor.OpenTelemetry.Exporter.Internals." + type, throwOnError: true)!;
        var mapping = helper.GetMethod(method, STATIC) ?? throw new MissingMethodException(type, method);
        var result = mapping.Invoke(null, arguments)!;
        // Some versions return the items alone, others in a tuple with their counts.
        return result as IEnumerable ?? result.GetType().GetField("Item1")!.GetValue(result)!;
    }

    private void Keep(object telemetry)
    {
        foreach (var item in (IEnumerable)telemetry)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                // The serialization interface is internal to Azure.Core.
                var type = item!.GetType();
                var serialization = type.GetInterfaces().Single(i => i.Name == "IUtf8JsonSerializable");
                serialization.GetMethod("Write")!.Invoke(item, [writer]);
            }
            items.Enqueue(Encoding.UTF8.GetString(stream.ToArray()));
        }
    }

    private sealed class Exporter<T>(Action<object> export) : BaseExporter<T>
        where T : class
    {
        public override ExportResult Export(in Batch<T> batch)
        {
            export(batch);
            return ExportResult.Success;
        }
    }
}
