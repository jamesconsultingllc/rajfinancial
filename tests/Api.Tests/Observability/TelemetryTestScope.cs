namespace RajFinancial.Api.Tests.Observability;

/// <summary>
/// Tells a test's telemetry listener which signals are its own (AB#1229).
/// </summary>
/// <remarks>
/// <para>
/// Meters and ActivitySources are process-wide, so a <c>MeterListener</c> or
/// <c>ActivityListener</c> also hears every test running in parallel. Their callbacks run on the
/// flow that emitted the signal, so a value held in an <see cref="AsyncLocal{T}"/> is visible in
/// them only for work started by the test that created the scope.
/// </para>
/// <para>
/// Every listener that collects signals creates one, and ignores a callback unless
/// <see cref="IsCurrent"/>. An <c>ActivityListener.Sample</c> returns
/// <c>ActivitySamplingResult.None</c> too, so another test's code does not start seeing spans.
/// Create the scope where the code under test is called from, or above it: a value set inside an
/// <c>async</c> method is seen by what that method calls, but does not flow back to its caller.
/// </para>
/// </remarks>
internal sealed class TelemetryTestScope
{
    private readonly AsyncLocal<bool> inScope = new();

    public TelemetryTestScope() => inScope.Value = true;

    public bool IsCurrent => inScope.Value;
}
