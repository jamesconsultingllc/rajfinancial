namespace RajFinancial.Client.Core.Configuration;

/// <summary>
/// Central registry of every <see cref="System.Diagnostics.ActivitySource"/> and
/// <see cref="System.Diagnostics.Metrics.Meter"/> name emitted by the Avalonia desktop client.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors the server-side <c>RajFinancial.Api.Configuration.ObservabilityDomains</c> pattern: one
/// domain per logical area, registered exactly once with the OpenTelemetry pipeline via
/// <c>.AddSource(All.ToArray())</c> / <c>.AddMeter(All.ToArray())</c>.
/// </para>
/// <para>
/// <strong>EventId range:</strong> 30000-39999 is reserved for <c>Client.Core</c>; 40000-49999 is
/// reserved for <c>Client.App</c> (see <c>ClientAppObservabilityDomains</c>). Source-generated
/// <c>[LoggerMessage]</c> methods anywhere in this assembly MUST use an EventId in 30000-39999.
/// Plan reference: <c>docs/plans/2026-05-11-avalonia-replacement-plan-a.md</c> §3.4.
/// </para>
/// <para>
/// <strong>How to add a domain:</strong> declare a new <c>public const string</c> following the
/// <c>RajFinancial.Client.{Area}</c> convention, append it to <see cref="All"/>, then register the
/// matching <c>ActivitySource</c> / <c>Meter</c> in the OTel pipeline. Architecture tests verify
/// uniqueness and the naming prefix.
/// </para>
/// </remarks>
public static class ClientObservabilityDomains
{
    /// <summary>Tracing + metrics for the desktop client bootstrap (host build, DI graph).</summary>
    public const string Bootstrap = "RajFinancial.Client.Bootstrap";

    /// <summary>Tracing + metrics for the Entra/MSAL authentication flow.</summary>
    /// <remarks>
    /// Producer added in a follow-up PR (<c>EntraAuthService</c>); domain reserved here so the OTel
    /// pipeline can be wired once and never re-touched as features land.
    /// </remarks>
    public const string Auth = "RajFinancial.Client.Auth";

    /// <summary>Tracing + metrics for the MemoryPack HTTP client.</summary>
    /// <remarks>
    /// Producer added in a follow-up PR (<c>MemoryPackApiClient</c>); domain reserved here so the
    /// OTel pipeline can be wired once and never re-touched as features land.
    /// </remarks>
    public const string Http = "RajFinancial.Client.Http";

    /// <summary>
    /// Every domain in this assembly, in registration order. Use this in OTel setup:
    /// <c>.WithTracing(b =&gt; b.AddSource(ClientObservabilityDomains.All.ToArray()))</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> All = [Bootstrap, Auth, Http];
}
