using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using Xunit;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Tools;

/// <summary>
/// PR-F (AB#661 cat 5): every <see cref="AiToolRegistry"/> metadata-validation
/// failure MUST emit one structured Warning log (EventId 8140) plus one
/// <c>ai.safety.registration_violation.count</c> increment with the closed
/// taxonomy tags before throwing. Both signals exist so abuse-detection and
/// operator dashboards can trend misconfiguration without relying on
/// unhandled-exception text in the host log.
///
/// Shares the <c>AiToolTelemetry</c> collection: <see cref="AiSafetyTelemetry.Meter"/>
/// is an alias for <see cref="AiToolTelemetry.Meter"/> and parallel MeterListener
/// subscriptions would observe each other's measurements.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class AiToolRegistryRegistrationLoggingTests
{
    private const string CounterName = "ai.safety.registration_violation.count";

    private static AIFunction MakeTool(string name) =>
        AIFunctionFactory.Create(() => "ok", name: name);

    private static IAiTelemetryRedactor Redactor() =>
        new DefaultAiTelemetryRedactor(
            Microsoft.Extensions.Options.Options.Create(new AiTelemetryRedactorOptions
            {
                MerchantHashSecret = new string('x', 32),
                HmacPrefixLength = 12,
            }));

    /// <summary>
    /// Test fixture for one scenario: pairs a <see cref="CapturingLogger{T}"/>
    /// with a <see cref="CapturingMeterListener"/>. Implements
    /// <see cref="IDisposable"/> so the test's <c>using var</c> always disposes
    /// the underlying <see cref="MeterListener"/> — without disposal, listeners
    /// remain active process-wide and observe measurements from later tests in
    /// the shared "AiToolTelemetry" collection (Meter is global state).
    /// </summary>
    private sealed class CaptureScope : IDisposable
    {
        public CapturingLogger<AiToolRegistry> Logger { get; } = new();
        public CapturingMeterListener Meter { get; } = new();

        public void Dispose() => Meter.Dispose();
    }

    private static void AssertViolation(
        CapturingMeterListener meter,
        CapturingLogger<AiToolRegistry> logger,
        string safetyInvariant,
        string errorType,
        string toolScope,
        string toolName)
    {
        var counters = meter.Counters.Where(c =>
            c.Name == CounterName
            && c.Tags.Any(t => t.Key == AiSafetyTelemetry.TagErrorType && (string?)t.Value == errorType)
            && c.Tags.Any(t => t.Key == AiSafetyTelemetry.TagToolName && (string?)t.Value == toolName))
            .ToList();
        counters.Should().ContainSingle(
            $"counter '{CounterName}' must be incremented exactly once for error_type={errorType} tool_name={toolName}");
        var counter = counters[0];
        counter.Value.Should().Be(1);
        counter.Tags.Should().ContainEquivalentOf(
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagSafetyInvariant, safetyInvariant));
        counter.Tags.Should().ContainEquivalentOf(
            new KeyValuePair<string, object?>(AiSafetyTelemetry.TagToolScope, toolScope));

        var entry = logger.Entries.SingleOrDefault(e =>
            e.EventId.Id == 8140
            && e.Message.Contains(errorType, StringComparison.Ordinal)
            && e.Message.Contains(toolName, StringComparison.Ordinal));
        entry.Should().NotBe(default((LogLevel, EventId, string)),
            $"log EventId 8140 must be emitted for error_type={errorType} tool_name={toolName}");
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain(safetyInvariant);
        entry.Message.Should().Contain(toolScope);
    }

    private static AiToolRegistry Build(
        CapturingLogger<AiToolRegistry> logger,
        params AiToolDescriptor[] descriptors) =>
        new(
            descriptors,
            new ServiceCollection().BuildServiceProvider(),
            Redactor(),
            NullLogger<SafetyAIFunction>.Instance,
            Mock.Of<IConfirmationTokenStore>(),
            NullLogger<AiConfirmFunction>.Instance,
            logger);

    [Fact]
    public void Duplicate_registration_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d1 = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "dup", _ => MakeTool("dup"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);
        var d2 = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "dup", _ => MakeTool("dup"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(logger, d1, d2))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Duplicate AI tool registration*");

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationUniqueness,
            AiSafetyTelemetry.ErrorTypeDuplicateRegistration,
            AiToolScopes.Diagnostics,
            "dup");
    }

    [Fact]
    public void An_invalid_tool_name_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "dotted.name", _ => MakeTool("dotted.name"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationMetadata,
            AiSafetyTelemetry.ErrorTypeToolNameInvalid,
            AiToolScopes.Diagnostics, "dotted.name");
    }

    [Fact]
    public void Kind_Unknown_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Unknown, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationMetadata,
            AiSafetyTelemetry.ErrorTypeKindUnknown,
            AiToolScopes.Diagnostics, "x");
    }

    [Fact]
    public void EntityScope_Unknown_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Read, EntityScopeRequirement.Unknown);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationMetadata,
            AiSafetyTelemetry.ErrorTypeEntityScopeUnknown,
            AiToolScopes.Diagnostics, "x");
    }

    [Fact]
    public void EntityScope_None_on_non_diagnostic_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Read, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantEntityScope,
            AiSafetyTelemetry.ErrorTypeEntityScopeNoneOnNonDiagnostic,
            AiToolScopes.Diagnostics, "x");
    }

    [Fact]
    public void WritePreview_missing_ConfirmName_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            "domain", "w", _ => MakeTool("w"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: null, PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeWritePreviewMissingConfirmName,
            "domain", "w");
    }

    [Fact]
    public void WritePreview_missing_PayloadType_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            "domain", "w", _ => MakeTool("w"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: null);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeWritePreviewMissingPayloadType,
            "domain", "w");
    }

    [Fact]
    public void ConfirmName_on_non_WritePreview_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None,
            ConfirmToolName: "y", PreviewPayloadType: null);

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeConfirmNameOnNonWritePreview,
            AiToolScopes.Diagnostics, "x");
    }

    [Fact]
    public void PayloadType_on_non_WritePreview_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "x", _ => MakeTool("x"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None,
            ConfirmToolName: null, PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(logger, d))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypePayloadTypeOnNonWritePreview,
            AiToolScopes.Diagnostics, "x");
    }

    [Fact]
    public void Confirm_not_registered_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var preview = new AiToolDescriptor(
            "domain", "wp", _ => MakeTool("wp"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "missing", PreviewPayloadType: typeof(object));

        FluentActions.Invoking(() => Build(logger, preview))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeConfirmNotRegistered,
            "domain", "wp");
    }

    [Fact]
    public void Referenced_tool_kind_mismatch_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var preview = new AiToolDescriptor(
            "domain", "wp", _ => MakeTool("wp"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: typeof(object));
        // Partner exists but has Kind=Read (not Confirm)
        var partner = new AiToolDescriptor(
            "domain", "c", _ => MakeTool("c"),
            AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim);

        FluentActions.Invoking(() => Build(logger, preview, partner))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeReferencedKindMismatch,
            "domain", "wp");
    }

    [Fact]
    public void Confirm_scope_mismatch_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var preview = new AiToolDescriptor(
            "domain", "wp", _ => MakeTool("wp"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: typeof(object));
        var partner = new AiToolDescriptor(
            "domain", "c", _ => MakeTool("c"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresHouseholdClaim);

        FluentActions.Invoking(() => Build(logger, preview, partner))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantEntityScope,
            AiSafetyTelemetry.ErrorTypeConfirmScopeMismatch,
            "domain", "wp");
    }

    [Fact]
    public void Confirm_double_referenced_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var p1 = new AiToolDescriptor(
            "domain", "wp1", _ => MakeTool("wp1"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: typeof(object));
        var p2 = new AiToolDescriptor(
            "domain", "wp2", _ => MakeTool("wp2"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresEntityClaim,
            ConfirmToolName: "c", PreviewPayloadType: typeof(object));
        var partner = new AiToolDescriptor(
            "domain", "c", _ => MakeTool("c"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        FluentActions.Invoking(() => Build(logger, p1, p2, partner))
            .Should().Throw<InvalidOperationException>();

        // Per-violator semantics: one log+counter event for EACH competing
        // WritePreview tool (wp1 and wp2), then a single aggregate throw.
        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeConfirmDoubleReferenced,
            "domain", "wp1");
        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeConfirmDoubleReferenced,
            "domain", "wp2");
    }

    [Fact]
    public void Orphan_confirm_logs_and_counts()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        // Two orphan Confirms — verify per-orphan emit.
        var o1 = new AiToolDescriptor(
            "domain", "c1", _ => MakeTool("c1"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);
        var o2 = new AiToolDescriptor(
            "domain", "c2", _ => MakeTool("c2"),
            AiToolKind.Confirm, EntityScopeRequirement.RequiresEntityClaim);

        FluentActions.Invoking(() => Build(logger, o1, o2))
            .Should().Throw<InvalidOperationException>();

        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeOrphanConfirm,
            "domain", "c1");
        AssertViolation(
            meter, logger,
            AiSafetyTelemetry.InvariantRegistrationPairing,
            AiSafetyTelemetry.ErrorTypeOrphanConfirm,
            "domain", "c2");
    }

    [Fact]
    public void Valid_registry_emits_no_violation_log_or_counter()
    {
        using var scope = new CaptureScope();
        var logger = scope.Logger;
        var meter = scope.Meter;
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics, "ok", _ => MakeTool("ok"),
            AiToolKind.Diagnostic, EntityScopeRequirement.None);

        FluentActions.Invoking(() => Build(logger, d)).Should().NotThrow();

        meter.Counters.Should().NotContain(c => c.Name == CounterName);
        logger.Entries.Should().NotContain(e => e.EventId.Id == 8140);
    }

    // --- helpers ---

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, eventId, formatter(state, exception)));
        }
    }

    private sealed class CapturingMeterListener : IDisposable
    {
        private readonly MeterListener _listener;
        private readonly TelemetryTestScope _scope = new();
        public List<(string Name, long Value, IReadOnlyList<KeyValuePair<string, object?>> Tags)> Counters { get; } = [];

        public CapturingMeterListener()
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
                if (_scope.IsCurrent)
                    Counters.Add((inst.Name, val, tags.ToArray()));
            });
            _listener.Start();
        }

        public void Dispose() => _listener.Dispose();
    }
}
