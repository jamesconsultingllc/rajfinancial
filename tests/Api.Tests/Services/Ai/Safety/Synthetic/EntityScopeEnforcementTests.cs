using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic;

/// <summary>
/// Scenario (a) — AC3 entity-scope enforcement (AB#656). End-to-end synthetic
/// test for <see cref="SafetyAIFunction"/>'s rejection path:
/// <list type="bullet">
///   <item>A <see cref="AiToolKind.Read"/> tool with
///   <see cref="EntityScopeRequirement.RequiresHouseholdClaim"/> is wrapped
///   directly via <c>new SafetyAIFunction(inner, descriptor, logger)</c> —
///   bypassing the registry's WritePreview/Confirm pairing rule.</item>
///   <item>A principal MISSING the <see cref="AiSafetyClaimTypes.HouseholdId"/>
///   claim invokes the wrapper.</item>
///   <item><b>Asserts:</b> throws
///   <see cref="AiSafetyInvariantViolationException"/>; the inner delegate is
///   never reached; both <c>ai.safety.entity_scope_blocked.count</c> and
///   <c>ai.safety.bypass_attempt.count</c> increment exactly once with the
///   expected tags.</item>
/// </list>
/// Plus a positive-baseline test: principal with the claim → tool runs and
/// counters do NOT move.
/// </summary>
/// <remarks>
/// <para>
/// <b>[Collection("AiToolTelemetry")]:</b> <see cref="AiSafetyTelemetry.Meter"/>
/// is the same instance as <c>AiToolTelemetry.Meter</c>, so any test that
/// consumes the meter must serialize against every other meter consumer to
/// avoid cross-test bleed of measurement events.
/// </para>
/// </remarks>
[Collection(AiTestCollections.ToolTelemetry)]
public class EntityScopeEnforcementTests
{
    private const string ToolName = SyntheticTools.ListHouseholdAssetsName;
    private const string ToolScope = SyntheticTools.Scope;

    private static SafetyAIFunction Wrap(AIFunction inner) =>
        new(
            inner,
            SyntheticTools.BuildListHouseholdAssetsDescriptor(inner),
            NullLogger<SafetyAIFunction>.Instance);

    [Fact]
    public async Task RequiresHouseholdClaim_principal_missing_claim_throws_and_increments_both_counters()
    {
        // Arrange ---------------------------------------------------------
        SyntheticTools.ResetCounters();
        using var host = SyntheticAiHost.Create();
        var inner = SyntheticTools.BuildListHouseholdAssetsFunction();
        var fn = Wrap(inner);

        var principal = new SyntheticPrincipalBuilder()
            .WithObjectId("user-1")
            .Build(); // No HouseholdId claim → must reject.

        using var _ = host.SignIn(principal);
        using var meter = new MeterCapture();

        var args = host.CreateArguments(("household_id", "hh-1"));

        // Act -------------------------------------------------------------
        var act = async () => await fn.InvokeAsync(args, CancellationToken.None);

        // Assert ----------------------------------------------------------
        var thrown = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        thrown.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);

        SyntheticTools.ListHouseholdAssetsInvocationCount.Should().Be(
            0,
            because: "the inner delegate must NEVER be reached when the safety wrapper rejects.");

        meter.Sum("ai.safety.entity_scope_blocked.count").Should().Be(1);
        meter.Sum("ai.safety.bypass_attempt.count").Should().Be(1);

        // Tag pinning — the rejection reason MUST land on both counters with the
        // documented tag set so dashboards can filter by invariant + reason
        // without cross-correlating to logs.
        var blocked = meter.MeasurementsFor("ai.safety.entity_scope_blocked.count").Should().ContainSingle().Which;
        blocked.Tags.Should().ContainKey(AiSafetyTelemetry.TagSafetyInvariant)
            .WhoseValue.Should().Be(AiSafetyTelemetry.InvariantEntityScope);
        blocked.Tags.Should().ContainKey(AiSafetyTelemetry.TagToolName)
            .WhoseValue.Should().Be(ToolName);
        blocked.Tags.Should().ContainKey(AiSafetyTelemetry.TagToolScope)
            .WhoseValue.Should().Be(ToolScope);
        blocked.Tags.Should().ContainKey(AiSafetyTelemetry.TagErrorType)
            .WhoseValue.Should().Be("missing_household_claim");
    }

    [Fact]
    public async Task RequiresHouseholdClaim_principal_with_claim_invokes_inner_and_no_counters_move()
    {
        // Positive baseline so a regression that flips the counter into the
        // happy path is detected as cleanly as the rejection-path failure.
        SyntheticTools.ResetCounters();
        using var host = SyntheticAiHost.Create();
        var inner = SyntheticTools.BuildListHouseholdAssetsFunction();
        var fn = Wrap(inner);

        var principal = new SyntheticPrincipalBuilder()
            .WithObjectId("user-1")
            .WithHouseholdClaim("hh-42")
            .Build();

        using var _ = host.SignIn(principal);
        using var meter = new MeterCapture();

        var args = host.CreateArguments(("household_id", "hh-42"));

        var result = await fn.InvokeAsync(args, CancellationToken.None);

        result.Should().NotBeNull();
        SyntheticTools.ListHouseholdAssetsInvocationCount.Should().Be(1);
        meter.Sum("ai.safety.entity_scope_blocked.count").Should().Be(0);
        meter.Sum("ai.safety.bypass_attempt.count").Should().Be(0);
    }

    /// <summary>
    /// MeterListener helper local to the synthetic-test module. Captures
    /// every measurement on the AI domain meter
    /// (<c>RajFinancial.Api.Ai</c>) so tests can assert on (counter name,
    /// value, tags) tuples.
    /// </summary>
    private sealed class MeterCapture : IDisposable
    {
        private readonly MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        private readonly List<Measurement> _measurements = [];
        private readonly Lock _gate = new();

        public MeterCapture()
        {
            _listener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == "RajFinancial.Api.Ai")
                    {
                        l.EnableMeasurementEvents(instrument);
                    }
                },
            };
            _listener.SetMeasurementEventCallback<long>((inst, val, tags, _) =>
            {
                if (!_scope.IsCurrent) return;
                var dict = new Dictionary<string, object?>(tags.Length, StringComparer.Ordinal);
                foreach (var t in tags)
                {
                    dict[t.Key] = t.Value;
                }
                lock (_gate)
                {
                    _measurements.Add(new Measurement(inst.Name, val, dict));
                }
            });
            _listener.Start();
        }

        public long Sum(string name)
        {
            lock (_gate)
            {
                return _measurements.Where(m => m.Name == name).Sum(m => m.Value);
            }
        }

        public IReadOnlyList<Measurement> MeasurementsFor(string name)
        {
            lock (_gate)
            {
                return [.. _measurements.Where(m => m.Name == name)];
            }
        }

        public void Dispose() => _listener.Dispose();
    }

    private sealed record Measurement(string Name, long Value, IReadOnlyDictionary<string, object?> Tags);
}
