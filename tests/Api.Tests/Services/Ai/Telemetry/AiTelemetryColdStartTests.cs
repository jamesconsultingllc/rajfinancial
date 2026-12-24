using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Runtime.Loader;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

// The isolated copy's instruments share the real meter's name, so nothing else may listen meanwhile.
[CollectionDefinition(nameof(AiTelemetryColdStartCollection), DisableParallelization = true)]
public sealed class AiTelemetryColdStartCollection;

[Collection(nameof(AiTelemetryColdStartCollection))]
public sealed class AiTelemetryColdStartTests
{
    private const string MeterName = "RajFinancial.Api.Ai";
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.NonPublic;

    [Theory]
    [InlineData("ai.tool.invocations.count", nameof(AiToolTelemetry.ToolInvocations))]
    [InlineData("ai.safety.citation_validation_failed.count", nameof(AiSafetyTelemetry.CitationValidationFailed))]
    public async Task Cold_publication_failure_leaves_only_that_instrument_unset(string failing, string unsetField)
    {
        // A fresh copy of the assembly has its own statics, so this is a first use whatever ran before.
        var isolated = new AssemblyLoadContext(nameof(AiTelemetryColdStartTests), isCollectible: true);
        var meters = new HashSet<Meter>();
        var published = new List<string>();
        Assembly? assembly = null;
        try
        {
            assembly = isolated.LoadFromAssemblyPath(typeof(AiToolTelemetry).Assembly.Location);
            using var listener = new MeterListener();
            var armed = false;
            listener.InstrumentPublished = (instrument, _) =>
            {
                // Start() replays instruments that already exist; only new ones belong to the copy.
                if (!armed || instrument.Meter.Name != MeterName) return;
                meters.Add(instrument.Meter);
                published.Add(instrument.Name);
                if (instrument.Name == failing)
                    throw new InvalidOperationException("synthetic listener failure");
            };
            listener.Start();
            armed = true;
            var logger = new Mock<ILogger>();
            logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);

            (await InvokeToolAsync(assembly, logger.Object)).Should().Be("synthetic result");
            (await ValidateAsync(assembly, """{"question":"synthetic","answer":"No figures.","citations":[]}""", logger.Object))
                .Should().BeNull();
            var rejection = await ValidateAsync(assembly, """{"question":"synthetic","answer":"You have 42 accounts.","citations":[]}""", logger.Object);
            rejection!.GetType().FullName.Should().Be(typeof(AiSafetyInvariantViolationException).FullName);

            published.Should().Contain(failing, "otherwise the publication was not cold");
            var instruments = new[] { typeof(AiToolTelemetry), typeof(AiSafetyTelemetry) }
                .SelectMany(type => assembly.GetType(type.FullName!, true)!.GetProperties(StaticMembers))
                .Where(property => typeof(Instrument).IsAssignableFrom(property.PropertyType))
                .ToList();
            instruments.Where(property => property.GetValue(null) is null).Select(property => property.Name)
                .Should().Equal(unsetField);
            logger.Invocations.Where(i => i.Method.Name == nameof(ILogger.Log))
                .Select(i => i.Arguments[2]!.ToString())
                .Should().ContainSingle(message => message!.Contains(failing))
                .Which.Should().Contain(typeof(InvalidOperationException).FullName)
                .And.NotContain("synthetic listener failure");
        }
        finally
        {
            // Unloading alone does not unregister the copy's process-wide meter and source.
            foreach (var meter in meters) meter.Dispose();
            var source = assembly?.GetType(typeof(AiToolTelemetry).FullName!, true)!
                .GetProperty(nameof(AiToolTelemetry.ActivitySource), StaticMembers);
            try
            {
                (source?.GetValue(null) as ActivitySource)?.Dispose();
            }
            catch (TargetInvocationException)
            {
                // A poisoned type initializer is the failure the test itself reports.
            }

            isolated.Unload();
        }
    }

    [Fact]
    public async Task A_listener_failing_as_the_source_is_created_does_not_fail_the_tool()
    {
        var isolated = new AssemblyLoadContext(nameof(AiTelemetryColdStartTests), isCollectible: true);
        try
        {
            var assembly = isolated.LoadFromAssemblyPath(typeof(AiToolTelemetry).Assembly.Location);
            var calls = 0;
            var armed = false;
            using var listener = new ActivityListener
            {
                ShouldListenTo = source =>
                {
                    if (!armed || source.Name != MeterName) return false;
                    calls++;
                    throw new InvalidOperationException("synthetic listener failure");
                },
            };
            ActivitySource.AddActivityListener(listener);
            armed = true;

            (await InvokeToolAsync(assembly, Mock.Of<ILogger>())).Should().Be("synthetic result");
            (await InvokeToolAsync(assembly, Mock.Of<ILogger>())).Should().Be("synthetic result");

            calls.Should().Be(1, "a source that failed is not created again");
        }
        finally
        {
            isolated.Unload();
        }
    }

    private static async Task<object?> InvokeToolAsync(Assembly assembly, ILogger logger)
    {
        var optionsType = assembly.GetType(typeof(AiTelemetryRedactorOptions).FullName!, true)!;
        var options = typeof(Options).GetMethod(nameof(Options.Create))!.MakeGenericMethod(optionsType)
            .Invoke(null, [Activator.CreateInstance(optionsType)]);
        var redactor = Create(assembly, typeof(DefaultAiTelemetryRedactor), options);
        var inner = AIFunctionFactory.Create(() => "synthetic result", "synthetic_tool");
        var tool = (AIFunction)Create(assembly, typeof(TelemetryAIFunction), inner, redactor, "synthetic.scope", logger);

        var result = await tool.InvokeAsync(new AIFunctionArguments());
        return result?.ToString();
    }

    private static async Task<Exception?> ValidateAsync(Assembly assembly, string answer, ILogger logger)
    {
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));
        var monitor = Mock.Of<IOptionsMonitor<AiOptions>>(options => options.CurrentValue == new AiOptions
        {
            Safety = new AiSafetyOptions { CitationRetryBudget = 0 },
        });
        var loggerType = typeof(Logger<>).MakeGenericType(
            assembly.GetType(typeof(CitationValidatingChatClient).FullName!, true)!);
        var loggers = Mock.Of<ILoggerFactory>(f => f.CreateLogger(It.IsAny<string>()) == logger);
        var client = (IChatClient)Create(assembly, typeof(CitationValidatingChatClient),
            inner.Object,
            default(AiProviderId),
            Create(assembly, typeof(AiRequestContextAccessor)),
            "synthetic-model",
            monitor,
            Create(assembly, typeof(AiProviderCapabilities), monitor),
            Activator.CreateInstance(loggerType, loggers));

        try
        {
            await client.GetResponseAsync([new ChatMessage(ChatRole.User, "synthetic question")]);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static object Create(Assembly assembly, Type type, params object?[] arguments) =>
        Activator.CreateInstance(
            assembly.GetType(type.FullName!, true)!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            arguments,
            culture: null)!;
}
