using System.Diagnostics;
using System.Diagnostics.Metrics;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Services.Ai.Telemetry;

/// <summary>
/// The AI domain's one <see cref="ActivitySource"/> and <see cref="Meter"/>. This type publishes
/// no instruments, so no listener callback can fail its initializer and take every user of the
/// source or meter down with it.
/// </summary>
internal static class AiTelemetrySources
{
    internal static readonly ActivitySource ActivitySource = new(ObservabilityDomains.Ai);
    internal static readonly Meter Meter = new(ObservabilityDomains.Ai);

    /// <summary>
    /// Creates an instrument, or returns null when publishing it fails. A
    /// <see cref="MeterListener"/> is told about a new instrument synchronously, and its failure
    /// must not fail the type initializer, and so the request, that first needed the instrument.
    /// </summary>
    internal static T? TryCreate<T>(Func<T> create)
        where T : Instrument
    {
        try
        {
            return create();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return null;
        }
    }
}
