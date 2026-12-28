using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Diagnostics.Metrics;
using Azure.Monitor.OpenTelemetry.Exporter;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OpenTelemetry;
using OpenTelemetry.Trace;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Ai;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;

namespace RajFinancial.Api.Tests.Observability;

// Each test builds a tracer provider, which listens to every registered source in the process.
[CollectionDefinition(nameof(ErrorTextRedactionCollection), DisableParallelization = true)]
public sealed class ErrorTextRedactionCollection;

/// <summary>
/// AB#1320: spans and logs carry codes, types, stack frames and IDs, never the text of an
/// exception. These run through the application's own telemetry registration.
/// </summary>
[Collection(nameof(ErrorTextRedactionCollection))]
public sealed class ErrorTextRedactionTests : IDisposable
{
    private const string MARKER = "synthetic-user-and-provider-text";

    private readonly CapturingProcessor spans = new();
    private readonly CapturingLoggerProvider logs = new();
    private readonly AzureMonitorMapping azureMonitor = new();
    private readonly ServiceProvider services;
    private readonly string checkout = Directory.CreateTempSubdirectory("redaction-").FullName;

    public ErrorTextRedactionTests()
    {
        var collection = new ServiceCollection();
        collection.AddLogging(logging =>
        {
            logging.AddProvider(logs);
            logging.AddOpenTelemetry(options => options.AddProcessor(azureMonitor.Logs));
        });
        // Development file logging wants a checkout, so it gets a throwaway one.
        Directory.CreateDirectory(Path.Join(checkout, "src"));
        File.WriteAllText(Path.Join(checkout, "src", "RajFinancial.sln"), string.Empty);
        var environment = Mock.Of<IHostEnvironment>(e =>
            e.EnvironmentName == Environments.Development && e.ContentRootPath == checkout);
        collection.AddApplicationObservability(environment, new ConfigurationBuilder().Build());
        collection.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans).AddProcessor(azureMonitor.Spans));
        services = collection.BuildServiceProvider();
        services.GetRequiredService<TracerProvider>();
    }

    public void Dispose()
    {
        services.Dispose();
        Directory.Delete(checkout, recursive: true);
    }

    private static Dictionary<string, Func<System.Exception>> Failures => new()
    {
        ["unexpected"] = () => new InvalidOperationException(MARKER, new IOException(MARKER)),
        ["aggregate"] = () => new AggregateException(MARKER,
            new InvalidOperationException(MARKER, new IOException(MARKER)), new FormatException(MARKER)),
        ["validation"] = () => new ValidationException(MARKER,
            new Dictionary<string, object> { ["Name"] = MARKER }, new FormatException(MARKER)),
        ["not found"] = () => new NotFoundException("SYNTHETIC_NOT_FOUND", MARKER),
        ["conflict"] = () => new ConflictException("SYNTHETIC_CONFLICT", MARKER),
        ["business rule"] = () => new BusinessRuleException("SYNTHETIC_RULE", MARKER),
        ["forbidden"] = () => new ForbiddenException(MARKER),
        ["precondition missing"] = () => new PreconditionException("SYNTHETIC_VERSION_REQUIRED", MARKER) { IsMissing = true },
        ["precondition failed"] = () => new PreconditionException("SYNTHETIC_VERSION_STALE", MARKER),
    };

    public static TheoryData<string> FailureNames() => new(Failures.Keys);

    [Theory]
    [MemberData(nameof(FailureNames))]
    public async Task A_failing_request_leaves_no_exception_text_in_spans_or_logs(string name)
    {
        var thrown = Thrown(Failures[name]());
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);
        var (context, _, _) = CreateContext(factory);
        using var source = new ActivitySource(ObservabilityDomains.Ai);

        using (source.StartActivity("invocation"))
        {
            await middleware.Invoke(context, _ => throw thrown);
        }

        spans.Text.Should().NotContain(MARKER).And.Contain(thrown.GetType().FullName);
        logs.Text.Should().NotContain(MARKER).And.Contain(thrown.GetType().FullName)
            .And.Contain("ExceptionMiddleware.Invoke", "the stack frames stay");
    }

    [Fact]
    public async Task Domain_codes_and_field_names_stay_in_the_log()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);

        foreach (var name in new[] { "validation", "not found", "business rule", "precondition missing", "precondition failed" })
        {
            var (context, _, _) = CreateContext(factory);
            await middleware.Invoke(context, _ => throw Failures[name]());
        }

        logs.Text.Should().Contain("Name").And.Contain("SYNTHETIC_NOT_FOUND").And.Contain("SYNTHETIC_RULE")
            .And.Contain(MiddlewareErrorCodes.ValidationFailed)
            .And.Contain("SYNTHETIC_VERSION_REQUIRED").And.Contain("SYNTHETIC_VERSION_STALE");
    }

    [Fact]
    public void Exception_text_is_removed_from_any_log_that_carries_the_exception()
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Synthetic.Library");
        var thrown = Thrown(new InvalidOperationException(MARKER, new IOException(MARKER + " inner")));

#pragma warning disable CA2254, CA1848
        logger.LogError(thrown, "Failed: {Message} | {Detail} | {Error}", thrown.Message, thrown.ToString(), thrown);
        logger.LogError("Failed without the exception argument: {Error}", thrown);
#pragma warning restore CA2254, CA1848

        logs.Text.Should().NotContain(MARKER).And.Contain(typeof(IOException).FullName)
            .And.Contain("Failed without the exception argument");
    }

    [Fact]
    public async Task Application_Insights_gets_the_frames_of_spans_and_logs_without_the_text()
    {
        var thrown = Thrown(new InvalidOperationException(MARKER, new IOException(MARKER)));
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);
        var (context, _, _) = CreateContext(factory);
        using var source = new ActivitySource(ObservabilityDomains.Ai);

        using (source.StartActivity("invocation"))
        {
            await middleware.Invoke(context, _ => throw thrown);
        }

        var type = typeof(InvalidOperationException).FullName;
        var exceptions = azureMonitor.Items.Where(item => item.Contains("ExceptionData", StringComparison.Ordinal));
        var fromSpan = exceptions.Where(item => item.Contains($"\"typeName\":\"{type}\"", StringComparison.Ordinal));
        var fromLog = exceptions.Where(item => item.Contains("\"exception.type\"", StringComparison.Ordinal));
        fromSpan.Should().NotBeEmpty().And.OnlyContain(item => item.Contains("ExceptionMiddleware.Invoke"));
        fromLog.Should().NotBeEmpty().And.OnlyContain(item =>
            item.Contains("\"exception.stacktrace\"") && item.Contains("ExceptionMiddleware.Invoke")
            && item.Contains(type!));
        azureMonitor.Text.Should().NotContain(MARKER);
    }

    [Fact]
    public void An_interpolated_message_does_not_keep_the_exception_text_in_its_template()
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Synthetic.Library");
        var thrown = Thrown(new InvalidOperationException(MARKER));

#pragma warning disable CA2254, CA1848
        logger.LogError(thrown, $"Failed: {thrown.Message}");
#pragma warning restore CA2254, CA1848

        logs.Text.Should().NotContain(MARKER).And.Contain("{OriginalFormat}=Failed: [redacted]");
        azureMonitor.Text.Should().NotContain(MARKER).And.Contain("Failed: [redacted]");
    }

    [Fact]
    public async Task Handled_failures_log_the_resource_the_field_path_and_the_invocation()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);
        var resource = Guid.NewGuid();
        System.Exception[] failures =
        [
            NotFoundException.Asset(resource),
            new ValidationException(MARKER, new Dictionary<string, object>
            {
                [$"Items[{MARKER}].Name"] = MARKER,
            }),
            new ValidationException(MARKER) { LogCode = "INVALID_ASSET_ID" },
        ];

        var function = string.Empty;
        foreach (var failure in failures)
        {
            var (context, _, _) = CreateContext(factory);
            function = context.FunctionDefinition.Name;
            await middleware.Invoke(context, _ => throw failure);
        }

        logs.Text.Should().NotContain(MARKER).And.Contain($"resource={resource}")
            .And.Contain("fields=Items[].Name").And.Contain("Validation failed: INVALID_ASSET_ID")
            .And.Contain($"in {function} (invocation ");
    }

    [Fact]
    public async Task A_not_found_message_that_names_two_resources_logs_both_IDs_and_no_text()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);
        var (context, _, _) = CreateContext(factory);
        var role = Guid.NewGuid();
        var entity = Guid.NewGuid();

        await middleware.Invoke(context, _ => throw new NotFoundException(
            "SYNTHETIC_NOT_FOUND", $"Role {role} was not found on entity {entity}. {MARKER}"));

        logs.Text.Should().NotContain(MARKER).And.Contain($"resource={role},{entity} ");
    }

    [Fact]
    public async Task An_unreadable_body_logs_its_position_as_numbers_and_no_parser_text()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        var middleware = new ExceptionMiddleware(
            services.GetRequiredService<ILogger<ExceptionMiddleware>>(), factory);
        var (context, _, _) = CreateContext(factory);

        await middleware.Invoke(context, _ => throw new ValidationException(
            MARKER, errors: null, new JsonException(MARKER, path: null, lineNumber: 2, bytePositionInLine: 17)));

        logs.Text.Should().NotContain(MARKER).And.Contain("LineNumber=2").And.Contain("BytePosition=17");
    }

    [Fact]
    public async Task A_failing_tool_leaves_no_exception_text_or_call_id_on_the_tool_span()
    {
        var tool = AIFunctionFactory.Create(
            string () => throw new InvalidOperationException(MARKER, new IOException(MARKER)), "synthetic_tool");
        var pipeline = AnthropicChatClientProvider.BuildPipeline(
            new OneToolCallClient(), new AiProviderOptions { Model = "synthetic-model" });
        var client = new ChatClientBuilder(pipeline).UseFunctionInvocation().Build();

        var response = await client.GetResponseAsync("question", new ChatOptions { Tools = [tool] });

        response.Text.Should().Contain("done");
        spans.Operations.Should().Contain("execute_tool");
        spans.Text.Should().NotContain(MARKER).And.Contain(typeof(InvalidOperationException).FullName);
    }

    [Theory]
    [InlineData("OpenTelemetry.Instrumentation.EntityFrameworkCore")]
    [InlineData("System.Net.Http")]
    public void Library_spans_lose_exception_text(string sourceName)
    {
        using var source = new ActivitySource(sourceName);

        using (var activity = source.StartActivity("synthetic"))
        {
            activity?.SetStatus(ActivityStatusCode.Error, MARKER);
            activity?.SetTag("exception.message", MARKER);
            activity?.SetTag("error.type", "synthetic_error");
            activity?.AddException(
                Thrown(new InvalidOperationException(MARKER, new IOException(MARKER))),
                new TagList { { "synthetic.detail", MARKER } });
        }

        var type = typeof(InvalidOperationException).FullName;
        spans.Text.Should().NotContain(MARKER).And.Contain("synthetic_error").And.Contain($"exception:exception.type={type}")
            .And.Contain("exception:exception.stacktrace=").And.Contain(nameof(Thrown), "the library's frames stay");
        azureMonitor.Text.Should().NotContain(MARKER).And.Contain(type);
        azureMonitor.Items.Should().Contain(item => item.Contains("ExceptionData", StringComparison.Ordinal)
            && item.Contains(nameof(Thrown), StringComparison.Ordinal));
    }

    [Fact]
    public void A_span_with_an_exception_event_added_directly_reaches_no_exporter()
    {
        using var source = new ActivitySource("System.Net.Http");
        var dropped = new ConcurrentQueue<string?>();
        using var meters = new MeterListener();
        meters.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Name == "telemetry.spans.dropped.count")
                listener.EnableMeasurementEvents(instrument);
        };
        meters.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
                dropped.Enqueue(tag.Value?.ToString());
        });
        meters.Start();

        for (var i = 0; i < 2; i++)
        {
            using var activity = source.StartActivity("synthetic-dropped");
            activity!.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
            {
                ["exception.message"] = MARKER,
            }));
        }

        source.StartActivity("synthetic-kept")?.Dispose();

        azureMonitor.Text.Should().Contain("synthetic-kept")
            .And.NotContain("synthetic-dropped").And.NotContain(MARKER);
        dropped.Should().Equal(source.Name, source.Name);
        logs.Text.Split('\n').Where(line => line.StartsWith("A span from", StringComparison.Ordinal))
            .Should().ContainSingle("there is one log for each source").Which.Should().Contain(source.Name);
    }

    [Fact]
    public void The_sources_of_dropped_spans_are_logged_up_to_a_bound()
    {
        using var processor = new SpanTextRedactionProcessor(
            services.GetRequiredService<ILogger<SpanTextRedactionProcessor>>());

        for (var i = 0; i < 100; i++)
        {
            using var source = new ActivitySource($"Synthetic.Library{i}");
            using var activity = new Activity("synthetic");
            activity.Start();
            activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
            activity.AddEvent(new ActivityEvent("exception"));
            processor.OnEnd(activity);
            activity.Recorded.Should().BeFalse();
        }

        logs.Text.Split('\n').Count(line => line.StartsWith("A span from", StringComparison.Ordinal))
            .Should().BeLessThanOrEqualTo(33);
    }

    [Fact]
    public void Recording_exception_events_does_not_make_activities_nobody_listens_to()
    {
        using var source = new ActivitySource($"Synthetic.Unheard.{Guid.NewGuid():N}");

        using var activity = source.StartActivity("synthetic");

        activity.Should().BeNull();
    }

    [Fact]
    public void An_exception_this_application_records_is_one_event_and_is_exported()
    {
        using var source = new ActivitySource(ObservabilityDomains.Ai);

        using (var activity = source.StartActivity("synthetic-own"))
        {
            activity!.RecordExceptionOutcome(Thrown(new InvalidOperationException(MARKER)));
            activity!.Events.Should().ContainSingle();
        }

        azureMonitor.Text.Should().Contain("synthetic-own").And.NotContain(MARKER);
    }

    [Fact]
    public void The_exception_recorder_stops_with_the_host()
    {
        services.Dispose();
        using var activity = new Activity("synthetic");
        activity.Start();

        activity.AddException(new InvalidOperationException(MARKER));

        activity.Events.Single().Tags.Should().Contain(tag => Equals(tag.Value, MARKER));
    }

    [Fact]
    public void An_exception_this_application_records_on_a_library_span_keeps_its_frames()
    {
        using var source = new ActivitySource("System.Net.Http");

        using (var activity = source.StartActivity("synthetic"))
        {
            activity?.RecordExceptionOutcome(Thrown(new InvalidOperationException(MARKER)));
        }

        spans.Text.Should().NotContain(MARKER).And.Contain("exception:exception.stacktrace=")
            .And.Contain(nameof(Thrown));
    }

    [Fact]
    public void Native_OpenAI_tracing_is_switched_off()
    {
        AppContext.TryGetSwitch("OpenAI.Experimental.EnableOpenTelemetry", out var enabled).Should().BeTrue();
        enabled.Should().BeFalse();
    }

    [Fact]
    public void Live_metrics_are_off_because_they_read_spans_that_are_not_exported()
    {
        var collection = new ServiceCollection();
        var environment = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Production);
        collection.AddApplicationObservability(environment, new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "InstrumentationKey=00000000-0000-0000-0000-000000000000",
            }).Build());
        using var production = collection.BuildServiceProvider();

        production.GetRequiredService<IOptionsMonitor<AzureMonitorExporterOptions>>().CurrentValue
            .EnableLiveMetrics.Should().BeFalse();
    }

    private static System.Exception Thrown(System.Exception error)
    {
        try
        {
            throw error;
        }
        catch (System.Exception caught) when (ReferenceEquals(caught, error))
        {
            return caught;
        }
    }

    private sealed class CapturingProcessor : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<Activity> ended = new();

        public IEnumerable<object?> Operations => ended.Select(a => a.GetTagItem("gen_ai.operation.name"));

        public string Text => string.Join('\n', ended.SelectMany(span =>
            new[] { span.DisplayName, span.StatusDescription }
                .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
                .Concat(span.Events.SelectMany(e => e.Tags.Select(tag => $"{e.Name}:{tag.Key}={tag.Value}")))));

        public override void OnEnd(Activity data) => ended.Enqueue(data);
    }

    // Keeps everything a sink could read: the message, the exception and the structured values.
    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> entries = new();

        public string Text => string.Join('\n', entries);

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, System.Exception? exception,
            Func<TState, System.Exception?, string> formatter)
        {
            entries.Enqueue(formatter(state, exception));
            if (exception is not null)
                entries.Enqueue($"{exception}\n{exception.Message}\n{exception.InnerException?.Message}");
            if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
                entries.Enqueue(string.Join('\n', values.Select(v => $"{v.Key}={v.Value}")));
        }

        public void Dispose()
        {
        }
    }

    private sealed class OneToolCallClient : IChatClient
    {
        private int calls;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ++calls == 1
                ? [new FunctionCallContent(MARKER, "synthetic_tool")]
                : [new TextContent("done")])));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
