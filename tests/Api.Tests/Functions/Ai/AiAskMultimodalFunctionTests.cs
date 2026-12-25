using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Mime;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Functions.Ai;

// Sampling the middleware source is process-wide and must not affect unrelated middleware tests.
[CollectionDefinition(nameof(AskMiddlewareTelemetryCollection), DisableParallelization = true)]
public sealed class AskMiddlewareTelemetryCollection;

[Collection(nameof(AskMiddlewareTelemetryCollection))]
public class AiAskMultimodalFunctionTests
{
    private const string Marker = "synthetic-attachment-marker";
    private const string AskCanceled = "AI_ASK_CANCELED";
    private const string ExceptionEventName = "exception";
    private const int AskFailedEventId = 8244;
    private const int RequestFailedEventId = 8224;
    private const int ContentNegotiationEventId = 5501;
    private const int BodyCapturedEventId = 5400;

    private static Counter<long> Requests => AiAskMultimodalTelemetry.Requests
        ?? throw new InvalidOperationException("Ask request counter was not published.");
    private static ObservableCounter<long> DiagnosticFailures => AiAskMultimodalTelemetry.DiagnosticFailures
        ?? throw new InvalidOperationException("Ask diagnostic counter was not published.");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cold_publication_failure_does_not_poison_Ask_telemetry_or_prevent_the_other_counter(bool failDiagnostics)
    {
        // A fresh copy gives this test first use regardless of the order in which xUnit ran the other tests.
        var isolated = new AssemblyLoadContext(nameof(AiAskMultimodalTelemetry), isCollectible: true);
        var original = typeof(AiAskMultimodalTelemetry);
        var diagnostic = DiagnosticFailures.Name;
        var requests = Requests.Name;
        var publications = new List<string>();
        try
        {
            var assembly = isolated.LoadFromAssemblyPath(original.Assembly.Location);
            var type = assembly.GetType(original.FullName!, true)!;
            var domain = assembly.GetType(typeof(AiToolTelemetry).FullName!, true)!;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            // Unloading alone does not unregister the isolated copy's process-wide instruments.
            using var meter = (Meter)domain.GetField(nameof(AiToolTelemetry.Meter), flags)!.GetValue(null)!;
            using var source = (ActivitySource)domain.GetProperty(nameof(AiToolTelemetry.ActivitySource), flags)!.GetValue(null)!;
            using var listener = new MeterListener();
            listener.InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter != meter || (instrument.Name != diagnostic && instrument.Name != requests)) return;
                publications.Add(instrument.Name);
                if (instrument.Name == (failDiagnostics ? diagnostic : requests))
                    throw new InvalidOperationException(Marker);
            };
            listener.Start();

            Action initialize = () => RuntimeHelpers.RunClassConstructor(type.TypeHandle);

            initialize.Should().NotThrow();
            publications.Should().BeEquivalentTo(diagnostic, requests);
            var unaffected = failDiagnostics ? nameof(AiAskMultimodalTelemetry.Requests)
                : nameof(AiAskMultimodalTelemetry.DiagnosticFailures);
            type.GetField(unaffected, flags)!.GetValue(null).Should().NotBeNull();
        }
        finally
        {
            isolated.Unload();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*/*")]
    [InlineData(SerializationFactory.JsonContentType)]
    [InlineData(SerializationFactory.MemoryPackContentType)]
    [InlineData($"{MediaTypeNames.Multipart.FormData}; boundary={Marker}")]
    public async Task Refusal_traces_and_logs_exclude_raw_Accept_and_multipart_metadata(string? accept)
    {
        var serviceLog = new Mock<ILogger<AiMultimodalAskService>>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object,
            serviceLogger: serviceLog.Object);
        if (accept is not null) request.Headers.Add(HeaderNames.Accept, accept);
        var negotiationLog = new CapturingLogger<ContentNegotiationMiddleware>();
        var validationLog = new CapturingLogger<ValidationMiddleware>();
        var exceptionLog = new CapturingLogger<ExceptionMiddleware>();
        var negotiation = new ContentNegotiationMiddleware(negotiationLog, ProductionFactory());
        var validation = new ValidationMiddleware(validationLog);
        using var listener = CaptureMiddlewareSpans();
        Activity? negotiationSpan = null;

        var (error, _) = await CaptureMiddlewareFailureAsync(() => negotiation.Invoke(context, ctx =>
        {
            negotiationSpan = Activity.Current;
            return validation.Invoke(ctx, inner => function.Ask(request, inner));
        }), exceptionLog);

        error.Should().BeOfType<AiSafetyInvariantViolationException>().Which.ErrorCode
            .Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        negotiationSpan!.GetTagItem(MiddlewareTelemetry.RequestContentTypeTag).Should().Be(MediaTypeNames.Multipart.FormData);
        negotiationSpan.GetTagItem(MiddlewareTelemetry.ResponseContentTypeTag).Should().Be(SerializationFactory.JsonContentType);
        serviceLog.VerifyNoOtherCalls();
        // The boundary, filename and multipart Accept value all carry the marker; only the media type may be logged.
        var logged = negotiationLog.Entries.Concat(validationLog.Entries).ToList();
        logged.Select(e => e.EventId).Should().BeEquivalentTo([ContentNegotiationEventId, BodyCapturedEventId]);
        logged.Should().OnlyContain(e => e.Text.Contains(MediaTypeNames.Multipart.FormData) && !e.Text.Contains(Marker));
        exceptionLog.Entries.Should().ContainSingle().Which.Text.Should()
            .Contain(AiSafetyErrorCodes.AskAttachmentsDisabled).And.NotContain(Marker);
    }

    [Fact]
    public async Task Unsupported_content_type_does_not_expose_metadata_to_tracing_or_logs()
    {
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object);
        request.Headers.Remove(HttpHeaderNames.ContentType);
        request.Headers.Add(HttpHeaderNames.ContentType, $"{MediaTypeNames.Application.Pdf}; name=\"{Marker}\"");
        var negotiationLog = new CapturingLogger<ContentNegotiationMiddleware>();
        var validationLog = new CapturingLogger<ValidationMiddleware>();
        var negotiation = new ContentNegotiationMiddleware(negotiationLog, ProductionFactory());
        var validation = new ValidationMiddleware(validationLog);
        using var listener = CaptureMiddlewareSpans();
        Activity? span = null;
        await negotiation.Invoke(context, ctx =>
        {
            span = Activity.Current;
            return validation.Invoke(ctx, inner => function.Ask(request, inner));
        });

        span!.GetTagItem(MiddlewareTelemetry.RequestContentTypeTag).Should().NotBeNull()
            .And.BeOfType<string>().Which.Should().NotContain(Marker);
        // Only non-multipart bodies reach validation with the raw header, so this is the case that proves 5400 reduces it.
        var logged = negotiationLog.Entries.Concat(validationLog.Entries).ToList();
        logged.Select(e => e.EventId).Should().BeEquivalentTo([ContentNegotiationEventId, BodyCapturedEventId]);
        logged.Should().NotContain(e => e.Text.Contains(Marker) || e.Text.Contains(MediaTypeNames.Application.Pdf));
    }

    [Fact]
    public async Task Cancellation_during_parsing_records_one_canceled_outcome_without_calling_the_provider()
    {
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(factory.Object);
        var token = new CancellationToken(canceled: true);
        context.SetCancellationToken(token);
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        var act = () => function.Ask(request, context);

        var error = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        error.CancellationToken.Should().Be(token);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AskCanceled);
        factory.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Cooperative_cancellation_preserves_the_token_but_not_the_provider_error()
    {
        using var source = new CancellationTokenSource();
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision))
            .Callback(() => source.Cancel())
            .Throws(new OperationCanceledException(Marker, new HttpRequestException(Marker), source.Token));
        var serviceLog = new Mock<ILogger<AiMultimodalAskService>>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(factory.Object, allowAttachments: true,
            serviceLogger: serviceLog.Object);
        context.SetCancellationToken(source.Token);

        var act = () => function.Ask(request, context);

        var error = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        error.CancellationToken.Should().Be(source.Token);
        error.ToString().Should().NotContain(Marker);
        serviceLog.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, MiddlewareErrorCodes.AuthForbidden)]
    [InlineData(HttpStatusCode.BadRequest, MiddlewareErrorCodes.ValidationFailed)]
    [InlineData(HttpStatusCode.UnprocessableEntity, AiSafetyErrorCodes.CitationValidationFailed)]
    [InlineData(HttpStatusCode.Conflict, AiSafetyErrorCodes.AskRejected)]
    [InlineData(HttpStatusCode.InternalServerError, MiddlewareErrorCodes.ConfigurationError)]
    public async Task Mapped_errors_keep_status_and_safe_codes_but_discard_untrusted_data(
        HttpStatusCode status, string expectedCode)
    {
        Exception failure = status switch
        {
            HttpStatusCode.Forbidden => new ForbiddenException(Marker),
            HttpStatusCode.BadRequest => new ValidationException(Marker, new() { [Marker] = Marker }),
            HttpStatusCode.UnprocessableEntity => new AiSafetyInvariantViolationException(expectedCode, Marker),
            HttpStatusCode.Conflict => new ConflictException(Marker, Marker),
            _ => new ConfigurationException(Marker),
        };
        failure.Data[Marker] = Marker;
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision)).Throws(failure);
        var (function, request, context) = await CreateAskAsync(factory.Object, allowAttachments: true);
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);
        using var listener = CaptureMiddlewareSpans();
        using var invocation = new Activity(nameof(Mapped_errors_keep_status_and_safe_codes_but_discard_untrusted_data)).Start();

        var (safe, span) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        span!.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be((int)status);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(expectedCode);
        ExceptionClassification.MapToResponseErrorCode(safe).Should().Be(expectedCode);
        safe.Data.Count.Should().Be(0);
        safe.InnerException.Should().BeNull();
        safe.ToString().Should().NotContain(Marker);
        if (safe is ValidationException validation) validation.Errors.Should().BeNull();
        invocation.Events.SelectMany(e => e.Tags).Should().NotContain(
            t => t.Value != null && t.Value.ToString()!.Contains(Marker));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_response_failure_is_sanitized_and_counted_once_as_rejected(bool failCreation)
    {
        CrossCuttingActivityEnricher.Register();
        using var scope = AmbientRequestContext.Push(new AmbientRequestContextValue(Guid.NewGuid(), Guid.NewGuid(), null, null, null));
        var spans = new List<Activity>();
        using var listener = CaptureAskSpans(spans);
        var serviceLogger = new Mock<ILogger<AiMultimodalAskService>>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true,
            serviceLogger: serviceLogger.Object);
        var failure = new IOException(Marker);
        var create = Mock.Get(request).Setup(r => r.CreateResponse());
        create.Callback(() =>
        {
            Activity.Current.Should().NotBeNull();
            Activity.Current!.OperationName.Should().Be(AiAskMultimodalTelemetry.SpanName);
            Activity.Current.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().BeNull();
            Activity.Current.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().BeNull();
        });
        if (failCreation) create.Throws(failure);
        else
        {
            var stream = new Mock<Stream>();
            stream.Setup(s => s.WriteAsync(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(failure);
            stream.Setup(s => s.WriteAsync(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(failure);
            create.Returns(new TestHttpResponseData(context, HttpStatusCode.OK) { Body = stream.Object });
        }
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        var act = () => function.Ask(request, context);

        var error = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        var span = spans.Should().ContainSingle().Which;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().BeNull();
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().BeNull();
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.GetTagItem(AiAskMultimodalTelemetry.TagOutcome).Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        span.GetTagItem(AiAskMultimodalTelemetry.TagFailureStage).Should().Be(AiAskMultimodalTelemetry.AnswerResponse);
        var recorded = span.Events.Should().ContainSingle().Which;
        recorded.Name.Should().Be(ExceptionEventName);
        recorded.Tags.Where(tag => tag.Key != "exception.stacktrace").Should().BeEquivalentTo(
        [
            new KeyValuePair<string, object?>(MiddlewareTelemetry.ExceptionTypeTag, failure.GetType().FullName),
            new KeyValuePair<string, object?>("exception.message", failure.GetType().FullName),
        ]);
        serviceLogger.VerifyNoOtherCalls();
        error.ToString().Should().NotContain(Marker);
        var tags = outcomes.Should().ContainSingle().Which;
        tags[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        tags[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
    }

    [Fact]
    public async Task Caller_cancellation_during_answer_write_leaves_the_Ask_span_anonymous_and_fault_free()
    {
        CrossCuttingActivityEnricher.Register();
        using var scope = AmbientRequestContext.Push(new(Guid.NewGuid(), Guid.NewGuid(), null, null, null));
        var spans = new List<Activity>();
        using var listener = CaptureAskSpans(spans);
        using var source = new CancellationTokenSource();
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true);
        context.SetCancellationToken(source.Token);
        var stream = new Mock<Stream>();
        stream.Setup(s => s.WriteAsync(It.IsAny<ReadOnlyMemory<byte>>(), source.Token))
            .Callback(() => source.Cancel()).ThrowsAsync(new OperationCanceledException(source.Token));
        stream.Setup(s => s.WriteAsync(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<int>(), source.Token))
            .Callback(() => source.Cancel()).ThrowsAsync(new OperationCanceledException(source.Token));
        Mock.Get(request).Setup(r => r.CreateResponse())
            .Returns(new TestHttpResponseData(context, HttpStatusCode.OK) { Body = stream.Object });
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        var act = () => function.Ask(request, context);

        (await act.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(source.Token);
        var span = spans.Should().ContainSingle().Which;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().BeNull();
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().BeNull();
        span.Status.Should().Be(ActivityStatusCode.Unset);
        span.Events.Should().BeEmpty();
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AskCanceled);
    }

    [Fact]
    public async Task Written_answer_counts_one_success_with_routing_and_attachment_tags()
    {
        CrossCuttingActivityEnricher.Register();
        var ambient = new AmbientRequestContextValue(Guid.NewGuid(), Guid.NewGuid(), null, null, null);
        using var scope = AmbientRequestContext.Push(ambient);
        var spans = new List<Activity>();
        using var listener = CaptureAskSpans(spans);
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true);
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        await function.Ask(request, context);

        var span = spans.Should().ContainSingle().Which;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().Be(ambient.UserId.ToString());
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().Be(ambient.TenantId.ToString());
        var tags = outcomes.Should().ContainSingle().Which;
        tags[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeSuccess);
        tags[AiAskMultimodalTelemetry.TagCapabilityProfile].Should().Be(nameof(AiCapabilityProfile.Vision));
        tags[AiAskMultimodalTelemetry.TagAttachmentCount].Should().Be(1);
        tags[AiAskMultimodalTelemetry.TagAttachmentKinds].Should().Be(AiAskMultimodalTelemetry.ImageKind);
    }

    private static IChatClientFactory AnsweringFactory(
        string reply = """{"answer":"ok","question":"Describe the file.","citations":[]}""")
    {
        var client = new Mock<IChatClient>();
        client.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision)).Returns(client.Object);
        return factory.Object;
    }

    [Theory]
    [InlineData(true, false, false, AiAskMultimodalTelemetry.OutcomeRejected)]
    [InlineData(false, false, false, AiAskMultimodalTelemetry.OutcomeSuccess)]
    [InlineData(false, true, false, AiAskMultimodalTelemetry.OutcomeSuccess)]
    [InlineData(false, false, true, AiAskMultimodalTelemetry.OutcomeSuccess)]
    public async Task Observer_IO_failure_after_a_write_does_not_trigger_a_middleware_replacement(
        bool malformed, bool failLogger, bool failStop, string expected)
    {
        var telemetry = new TelemetryTestScope();
        var logger = new Mock<ILogger<AiAskMultimodalFunction>>();
        if (failLogger) logger.Setup(l => l.IsEnabled(LogLevel.Information)).Throws(new IOException(Marker));
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true,
            functionLogger: logger.Object);
        if (malformed) context.Items[FunctionContextKeys.RequestBodyBytes] = Array.Empty<byte>();
        using var spans = CaptureAskSpans([], failStop);
        var middleware = new ExceptionMiddleware(NullLogger<ExceptionMiddleware>.Instance, ProductionFactory());
        var outcomes = new List<object?>();
        var faults = new List<long>();
        using var listener = new MeterListener();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (!telemetry.IsCurrent) return;
            if (instrument == DiagnosticFailures)
            {
                faults.Add(value);
                return;
            }
            outcomes.Add(tags.ToArray().ToDictionary()[AiAskMultimodalTelemetry.TagOutcome]);
            if (!failLogger && !failStop) throw new IOException(Marker);
        });
        listener.EnableMeasurementEvents(Requests);
        listener.EnableMeasurementEvents(DiagnosticFailures);
        listener.Start();
        listener.RecordObservableInstruments();

        HttpResponseData? prepared = null;
        await middleware.Invoke(context, async ctx => { prepared = await function.Ask(request, ctx); });

        listener.RecordObservableInstruments();
        faults.Should().HaveCount(2);
        faults[1].Should().Be(faults[0] + 1);
        prepared.Should().NotBeNull();
        outcomes.Should().Equal(expected);
        Mock.Get(request).Verify(r => r.CreateResponse(), Times.Once);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    public async Task Faulty_diagnostics_cannot_replace_a_refusal_or_reach_the_provider(
        bool failLogging, bool aggregate, bool denied)
    {
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        Exception failure = denied ? new UnauthorizedAccessException(Marker) : new IOException(Marker);
        if (aggregate) failure = new AggregateException(failure, new UnauthorizedAccessException(Marker));
        var gateLog = failLogging ? new FailingWarningLogger<AiAskAttachmentGate>(failure) : null;
        var (function, request, context) = await CreateAskAsync(factory.Object, gateLogger: gateLog);
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes, fail: !failLogging);

        var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        if (gateLog is not null) gateLog.WriteAttempts.Should().Be(1);
        error.Should().BeOfType<AiSafetyInvariantViolationException>().Which.ErrorCode
            .Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        error.ToString().Should().NotContain(Marker);
        var outcome = outcomes.Should().ContainSingle().Which;
        outcome[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        outcome[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Activity_observer_IO_failure_keeps_the_refusal_and_restores_the_parent(bool failStart)
    {
        var telemetry = new TelemetryTestScope();
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(factory.Object);
        using var parent = new Activity(nameof(Activity_observer_IO_failure_keeps_the_refusal_and_restores_the_parent)).Start();
        var outcomes = new List<Dictionary<string, object?>>();
        Activity? currentAtMeasurement = null;
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            if (!telemetry.IsCurrent) return;
            currentAtMeasurement = Activity.Current;
            outcomes.Add(tags.ToArray().ToDictionary());
        });
        meter.EnableMeasurementEvents(Requests);
        meter.Start();
        var faults = 0;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStarted = activity =>
            {
                if (!telemetry.IsCurrent) return;
                if (!failStart || activity.OperationName != AiAskMultimodalTelemetry.SpanName) return;
                faults++;
                throw new IOException(Marker);
            },
            ActivityStopped = activity =>
            {
                if (!telemetry.IsCurrent) return;
                if (failStart || activity.OperationName != AiAskMultimodalTelemetry.SpanName) return;
                faults++;
                throw new IOException(Marker);
            },
        };
        ActivitySource.AddActivityListener(listener);

        var act = () => function.Ask(request, context);

        var refusal = (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which;
        refusal.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        refusal.ToString().Should().NotContain(Marker);
        faults.Should().Be(1);
        currentAtMeasurement.Should().BeSameAs(parent);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode]
            .Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_parent_restoration_observer_keeps_the_refusal_and_restores_the_parent(bool throughFunction)
    {
        var telemetry = new TelemetryTestScope();
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(factory.Object);
        using var parent = new Activity(nameof(Failed_parent_restoration_observer_keeps_the_refusal_and_restores_the_parent)).Start();
        Activity? currentAtMeasurement = null;
        var faults = new List<long>();
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (!telemetry.IsCurrent) return;
            if (instrument == DiagnosticFailures) faults.Add(value);
            else currentAtMeasurement = Activity.Current;
        });
        meter.EnableMeasurementEvents(Requests);
        meter.EnableMeasurementEvents(DiagnosticFailures);
        meter.Start();
        meter.RecordObservableInstruments();
        using var spans = CaptureAskSpans([], failStop: true);
        // Throw once, only on the synchronous fallback restoration; a throwing handler during an
        // execution-context switch would terminate the test process.
        var armed = 1;
        void FailRestoration(object? _, ActivityChangedEventArgs change)
        {
            if (change.Current == parent && change.Previous?.Parent == parent && Interlocked.Exchange(ref armed, 0) == 1)
                throw new InvalidOperationException(Marker);
        }

        Activity.CurrentChanged += FailRestoration;
        try
        {
            AiSafetyInvariantViolationException refusal;
            if (throughFunction)
            {
                var act = () => function.Ask(request, context);
                refusal = (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which;
                currentAtMeasurement.Should().BeSameAs(parent);
            }
            else
            {
                // No async boundary: the caller's context cannot mask a missing restoration.
                var gate = new AiAskAttachmentGate(Options.Create(new AiAskMultimodalOptions()),
                    NullLogger<AiAskAttachmentGate>.Instance);
                var refuse = () => gate.EnsureAllowed(attachmentCount: 1);
                refusal = refuse.Should().Throw<AiSafetyInvariantViolationException>().Which;
                Activity.Current.Should().BeSameAs(parent);
            }

            refusal.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
            refusal.ToString().Should().NotContain(Marker);
        }
        finally
        {
            Activity.CurrentChanged -= FailRestoration;
        }

        armed.Should().Be(0);
        meter.RecordObservableInstruments();
        faults.Should().HaveCount(2);
        faults[1].Should().Be(faults[0] + 2);
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, NonIoObserver.Logger)]
    [InlineData(true, NonIoObserver.Span)]
    [InlineData(true, NonIoObserver.Metric)]
    [InlineData(false, NonIoObserver.Logger)]
    [InlineData(false, NonIoObserver.Span)]
    [InlineData(false, NonIoObserver.Metric)]
    public async Task Non_IO_observer_failures_are_counted_without_replacing_a_refusal_or_written_answer(
        bool refusal, NonIoObserver observer)
    {
        var telemetry = new TelemetryTestScope();
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        var functionLog = new Mock<ILogger<AiAskMultimodalFunction>>();
        var gateLog = new Mock<ILogger<AiAskAttachmentGate>>();
        if (observer == NonIoObserver.Logger)
        {
            if (refusal) gateLog.Setup(l => l.IsEnabled(LogLevel.Warning)).Throws(new InvalidOperationException(Marker));
            else functionLog.Setup(l => l.IsEnabled(LogLevel.Information)).Throws(new InvalidOperationException(Marker));
        }
        var (function, request, context) = await CreateAskAsync(refusal ? factory.Object : AnsweringFactory(),
            allowAttachments: !refusal, functionLogger: functionLog.Object, gateLogger: gateLog.Object);
        using var spans = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStarted = activity =>
            {
                if (!telemetry.IsCurrent) return;
                if (observer == NonIoObserver.Span && activity.OperationName == AiAskMultimodalTelemetry.SpanName)
                    throw new InvalidOperationException(Marker);
            },
        };
        ActivitySource.AddActivityListener(spans);
        var outcomes = new List<object?>();
        var faults = new List<long>();
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (!telemetry.IsCurrent) return;
            if (instrument == DiagnosticFailures)
            {
                faults.Add(value);
                return;
            }
            outcomes.Add(tags.ToArray().ToDictionary()[AiAskMultimodalTelemetry.TagOutcome]);
            if (observer == NonIoObserver.Metric) throw new InvalidOperationException(Marker);
        });
        meter.EnableMeasurementEvents(Requests);
        meter.EnableMeasurementEvents(DiagnosticFailures);
        meter.Start();
        meter.RecordObservableInstruments();

        if (refusal)
        {
            var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));
            error.Should().BeOfType<AiSafetyInvariantViolationException>().Which.ErrorCode
                .Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
            error.ToString().Should().NotContain(Marker);
            outcomes.Should().Equal(AiAskMultimodalTelemetry.OutcomeRejected);
            factory.VerifyNoOtherCalls();
        }
        else
        {
            var middleware = new ExceptionMiddleware(NullLogger<ExceptionMiddleware>.Instance, ProductionFactory());
            HttpResponseData? prepared = null;
            await middleware.Invoke(context, async ctx => { prepared = await function.Ask(request, ctx); });
            prepared.Should().NotBeNull();
            prepared!.StatusCode.Should().Be(HttpStatusCode.OK);
            outcomes.Should().Equal(AiAskMultimodalTelemetry.OutcomeSuccess);
            Mock.Get(request).Verify(r => r.CreateResponse(), Times.Once);
        }

        meter.RecordObservableInstruments();
        faults.Should().HaveCount(2);
        faults[1].Should().Be(faults[0] + 1);
    }

    public enum NonIoObserver { Logger, Span, Metric }

    public enum MixedFailure { Flat, Nested, EmptyBranch }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task Parser_warning_sink_write_failure_preserves_one_validation_rejection_without_a_provider_call(
        bool aggregate, bool denied, bool nested)
    {
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        Exception failure = denied ? new UnauthorizedAccessException(Marker) : new IOException(Marker);
        if (aggregate) failure = new AggregateException(failure, new IOException(Marker));
        if (nested) failure = new AggregateException(failure);
        var logger = new FailingWarningLogger<AiAskMultimodalFunction>(failure);
        var (function, request, context) = await CreateAskAsync(factory.Object, functionLogger: logger);
        context.Items[FunctionContextKeys.RequestBodyBytes] = Array.Empty<byte>();
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        await function.Ask(request, context);

        logger.WriteAttempts.Should().Be(1);
        var outcome = outcomes.Should().ContainSingle().Which;
        outcome[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        outcome[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
        Mock.Get(request).Verify(r => r.CreateResponse(), Times.Once);
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(MixedFailure.Flat)]
    [InlineData(MixedFailure.Nested)]
    [InlineData(MixedFailure.EmptyBranch)]
    public async Task Parser_warning_mixed_failure_still_propagates_sanitized_without_a_provider_call(MixedFailure shape)
    {
        var factory = new Mock<IChatClientFactory>(MockBehavior.Strict);
        var failure = new AggregateException(new IOException(Marker), new InvalidOperationException(Marker));
        var logger = new FailingWarningLogger<AiAskMultimodalFunction>(shape switch
        {
            MixedFailure.Nested => new AggregateException(failure),
            MixedFailure.EmptyBranch => new AggregateException(new IOException(Marker), new AggregateException()),
            _ => failure,
        });
        var (function, request, context) = await CreateAskAsync(factory.Object, functionLogger: logger);
        context.Items[FunctionContextKeys.RequestBodyBytes] = Array.Empty<byte>();
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        var act = () => function.Ask(request, context);

        var error = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        logger.WriteAttempts.Should().Be(1);
        error.ToString().Should().NotContain(Marker);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
        Mock.Get(request).Verify(r => r.CreateResponse(), Times.Never);
        factory.VerifyNoOtherCalls();
    }

    public enum CitationReply { Empty, JsonNull, Malformed }

    public enum SinkWriteFailure { Io, Denied, AggregatedIo }

    [Theory]
    [InlineData(CitationReply.Empty, SinkWriteFailure.Io)]
    [InlineData(CitationReply.JsonNull, SinkWriteFailure.Io)]
    [InlineData(CitationReply.Malformed, SinkWriteFailure.Io)]
    [InlineData(CitationReply.Empty, SinkWriteFailure.Denied)]
    [InlineData(CitationReply.JsonNull, SinkWriteFailure.Denied)]
    [InlineData(CitationReply.Malformed, SinkWriteFailure.Denied)]
    [InlineData(CitationReply.Empty, SinkWriteFailure.AggregatedIo)]
    [InlineData(CitationReply.JsonNull, SinkWriteFailure.AggregatedIo)]
    [InlineData(CitationReply.Malformed, SinkWriteFailure.AggregatedIo)]
    public async Task Citation_warning_sink_write_failure_preserves_the_citation_failure(CitationReply reply,
        SinkWriteFailure shape)
    {
        Exception failure = shape switch
        {
            SinkWriteFailure.Io => new IOException(Marker),
            SinkWriteFailure.Denied => new UnauthorizedAccessException(Marker),
            SinkWriteFailure.AggregatedIo => new AggregateException(new IOException(Marker)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        var (error, status, outcome, writes, faults) = await AskWithFailingCitationWarningAsync(reply, failure);

        writes.Should().Be(1);
        error.Should().BeOfType<AiSafetyInvariantViolationException>().Which.ErrorCode
            .Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
        status.Should().Be((int)HttpStatusCode.UnprocessableEntity);
        outcome[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
        faults.Should().Be(1);
        error.ToString().Should().NotContain(Marker);
    }

    [Theory]
    [InlineData(CitationReply.Empty)]
    [InlineData(CitationReply.JsonNull)]
    [InlineData(CitationReply.Malformed)]
    public async Task Citation_warning_non_write_failure_still_propagates_sanitized(CitationReply reply)
    {
        var (error, status, outcome, writes, faults) =
            await AskWithFailingCitationWarningAsync(reply, new InvalidOperationException(Marker));

        writes.Should().Be(1);
        error.Should().BeOfType<InvalidOperationException>();
        status.Should().Be((int)HttpStatusCode.InternalServerError);
        outcome[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
        faults.Should().Be(0);
        error.ToString().Should().NotContain(Marker);
    }

    private static async Task<(Exception Error, object? Status, Dictionary<string, object?> Outcome, int Writes, long Faults)>
        AskWithFailingCitationWarningAsync(CitationReply reply, Exception failure)
    {
        var telemetry = new TelemetryTestScope();
        var logger = new FailingWarningLogger<AiMultimodalAskService>(failure);
        var text = reply switch
        {
            CitationReply.Empty => string.Empty,
            CitationReply.JsonNull => "null",
            CitationReply.Malformed => "{" + Marker,
            _ => throw new ArgumentOutOfRangeException(nameof(reply)),
        };
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(text), allowAttachments: true,
            serviceLogger: logger);
        var outcomes = new List<Dictionary<string, object?>>();
        var faults = new List<long>();
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (!telemetry.IsCurrent) return;
            if (instrument == DiagnosticFailures) faults.Add(value);
            else outcomes.Add(tags.ToArray().ToDictionary());
        });
        meter.EnableMeasurementEvents(Requests);
        meter.EnableMeasurementEvents(DiagnosticFailures);
        meter.Start();
        meter.RecordObservableInstruments();
        using var spans = CaptureMiddlewareSpans();
        using var invocation = new Activity(nameof(AskWithFailingCitationWarningAsync)).Start();

        var (error, span) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        meter.RecordObservableInstruments();
        faults.Should().HaveCount(2);
        var outcome = outcomes.Should().ContainSingle().Which;
        outcome[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        error.InnerException.Should().BeNull();
        invocation.Events.SelectMany(e => e.Tags).Should().NotContain(
            t => t.Value != null && t.Value.ToString()!.Contains(Marker));
        Mock.Get(request).Verify(r => r.CreateResponse(), Times.Never);
        return (error, span!.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag), outcome, logger.WriteAttempts,
            faults[1] - faults[0]);
    }

    [Fact]
    public async Task Faulty_counter_cannot_mask_caller_cancellation()
    {
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object);
        var token = new CancellationToken(canceled: true);
        context.SetCancellationToken(token);
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes, fail: true);
        var middleware = new ExceptionMiddleware(NullLogger<ExceptionMiddleware>.Instance, ProductionFactory());

        var act = () => middleware.Invoke(context, ctx => function.Ask(request, ctx));

        var error = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        error.CancellationToken.Should().Be(token);
        error.ToString().Should().NotContain(Marker);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(AskCanceled);
        Mock.Get(request).Verify(r => r.CreateResponse(), Times.Never);
    }

    [Fact]
    public async Task Failure_logger_and_counter_IO_faults_do_not_escape_or_replace_delivery_failure()
    {
        var logger = new Mock<ILogger<AiAskMultimodalFunction>>();
        logger.Setup(l => l.IsEnabled(LogLevel.Error)).Throws(new IOException(Marker));
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true,
            functionLogger: logger.Object);
        Mock.Get(request).Setup(r => r.CreateResponse()).Throws(new TimeoutException(Marker));
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes, fail: true);

        var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        error.Should().BeOfType<TimeoutException>();
        error.ToString().Should().NotContain(Marker);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
    }

    private static MeterListener CaptureOutcomes(List<Dictionary<string, object?>> outcomes, bool fail = false)
    {
        var telemetry = new TelemetryTestScope();
        var listener = new MeterListener();
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            if (!telemetry.IsCurrent) return;
            outcomes.Add(tags.ToArray().ToDictionary());
            if (fail) throw new IOException(Marker);
        });
        listener.EnableMeasurementEvents(Requests);
        listener.Start();
        return listener;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unexpected_request_failures_are_sanitized_and_counted_once(bool failResponse)
    {
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object);
        var failure = new IOException(Marker);
        if (failResponse)
        {
            context.Items[FunctionContextKeys.RequestBodyBytes] = Array.Empty<byte>();
            Mock.Get(request).Setup(r => r.CreateResponse()).Throws(failure);
        }
        else
        {
            Mock.Get(request).SetupGet(r => r.Body).Throws(failure);
        }
        var outcomes = new List<Dictionary<string, object?>>();
        using var meter = CaptureOutcomes(outcomes);

        var act = () => function.Ask(request, context);

        var error = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        error.ToString().Should().NotContain(Marker);
        error.InnerException.Should().BeNull();
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
    }

    [Theory]
    [InlineData(true, false, AiAskMultimodalTelemetry.ClientResolution)]
    [InlineData(false, false, AiAskMultimodalTelemetry.ChatPipeline)]
    [InlineData(false, true, AiAskMultimodalTelemetry.ChatPipeline)]
    public async Task Ask_failures_preserve_stage_without_exposing_request_data_to_exception_middleware(
        bool failResolution, bool timeout, string expectedStage)
    {
        var telemetry = new TelemetryTestScope();
        Exception failure = timeout ? new TaskCanceledException(Marker) : new HttpRequestException(Marker);
        var client = new Mock<IChatClient>();
        client.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
                It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        var factory = new Mock<IChatClientFactory>();
        var resolution = factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision));
        if (failResolution) resolution.Throws(failure);
        else resolution.Returns(client.Object);
        var (function, request, context) = await CreateAskAsync(factory.Object, allowAttachments: true);
        var spans = new List<Activity>();
        using var listener = CaptureAskSpans(spans);
        var outcomes = new List<long>();
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((_, value, _, _) =>
        {
            if (telemetry.IsCurrent) outcomes.Add(value);
        });
        meter.EnableMeasurementEvents(Requests);
        meter.Start();
        using var invocation = new Activity(nameof(Ask_failures_preserve_stage_without_exposing_request_data_to_exception_middleware)).Start();

        var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        client.Verify(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
            It.IsAny<CancellationToken>()), failResolution ? Times.Never() : Times.Once());
        outcomes.Should().Equal(1L);
        var span = spans.Should().ContainSingle().Which;
        span.GetTagItem(AiAskMultimodalTelemetry.TagFailureStage).Should().Be(expectedStage);
        span.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(failure.GetType().FullName);
        error.Should().BeOfType(timeout ? typeof(TimeoutException) : typeof(InvalidOperationException));
        error.ToString().Should().NotContain(Marker);
        error.Message.Should().NotContainEquivalentOf("provider");
        invocation.Status.Should().Be(ActivityStatusCode.Error);
        invocation.Events.SelectMany(e => e.Tags).Should().NotContain(
            t => t.Value != null && t.Value.ToString()!.Contains(Marker));
    }

    [Theory]
    [InlineData(true, ActivitySamplingResult.None)]
    [InlineData(false, ActivitySamplingResult.None)]
    [InlineData(true, ActivitySamplingResult.PropagationData)]
    [InlineData(false, ActivitySamplingResult.PropagationData)]
    [InlineData(true, ActivitySamplingResult.AllDataAndRecorded)]
    [InlineData(false, ActivitySamplingResult.AllDataAndRecorded)]
    public async Task Service_failures_are_logged_once_regardless_of_Ask_span_sampling(
        bool failResolution, ActivitySamplingResult sampling)
    {
        var asks = new List<Activity>();
        using var listener = SampleAskSpans(sampling, asks);
        var failure = new HttpRequestException(Marker);
        var client = new Mock<IChatClient>();
        client.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
                It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        var factory = new Mock<IChatClientFactory>();
        var resolution = factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision));
        if (failResolution) resolution.Throws(failure);
        else resolution.Returns(client.Object);
        var serviceLog = new CapturingLogger<AiMultimodalAskService>();
        var functionLog = new CapturingLogger<AiAskMultimodalFunction>();
        var (function, request, context) = await CreateAskAsync(factory.Object, allowAttachments: true,
            serviceLogger: serviceLog, functionLogger: functionLog);

        var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        error.Should().BeOfType<InvalidOperationException>();
        AssertAskSampling(asks, sampling);
        AssertOneSanitizedFailureLog(serviceLog.Entries.Concat(functionLog.Entries), AskFailedEventId,
            failResolution ? AiAskMultimodalTelemetry.ClientResolution : AiAskMultimodalTelemetry.ChatPipeline,
            typeof(HttpRequestException));
    }

    // The service leaves answer-delivery failures to the function, so 8224 is their only log.
    [Theory]
    [InlineData(ActivitySamplingResult.None)]
    [InlineData(ActivitySamplingResult.PropagationData)]
    [InlineData(ActivitySamplingResult.AllDataAndRecorded)]
    public async Task Answer_delivery_failures_are_logged_once_regardless_of_Ask_span_sampling(
        ActivitySamplingResult sampling)
    {
        var asks = new List<Activity>();
        using var listener = SampleAskSpans(sampling, asks);
        var serviceLog = new CapturingLogger<AiMultimodalAskService>();
        var functionLog = new CapturingLogger<AiAskMultimodalFunction>();
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true,
            serviceLogger: serviceLog, functionLogger: functionLog);
        Mock.Get(request).Setup(r => r.CreateResponse()).Throws(new IOException(Marker));

        var (error, _) = await CaptureMiddlewareFailureAsync(() => function.Ask(request, context));

        error.Should().BeOfType<InvalidOperationException>();
        AssertAskSampling(asks, sampling);
        AssertOneSanitizedFailureLog(serviceLog.Entries.Concat(functionLog.Entries), RequestFailedEventId,
            AiAskMultimodalTelemetry.AnswerResponse, typeof(IOException));
    }

    // This collection runs alone, so this listener alone decides whether the Ask span exists or is recorded.
    private static ActivityListener SampleAskSpans(ActivitySamplingResult sampling, List<Activity> asks)
    {
        var telemetry = new TelemetryTestScope();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? sampling : ActivitySamplingResult.None,
            ActivityStarted = activity =>
            {
                if (!telemetry.IsCurrent) return;
                if (activity.OperationName == AiAskMultimodalTelemetry.SpanName) asks.Add(activity);
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static void AssertAskSampling(List<Activity> asks, ActivitySamplingResult sampling)
    {
        if (sampling == ActivitySamplingResult.None)
        {
            asks.Should().BeEmpty();
            return;
        }

        var ask = asks.Should().ContainSingle().Which;
        ask.IsAllDataRequested.Should().Be(sampling != ActivitySamplingResult.PropagationData);
        ask.Recorded.Should().Be(sampling == ActivitySamplingResult.AllDataAndRecorded);
    }

    private static void AssertOneSanitizedFailureLog(IEnumerable<(LogLevel Level, int EventId, string Text)> written,
        int eventId, string stage, Type errorType)
    {
        var entries = written.ToList();
        entries.Should().NotContain(e => e.Text.Contains(Marker));
        var logged = entries.Where(e => e.Level >= LogLevel.Warning).Should().ContainSingle().Which;
        logged.Level.Should().Be(LogLevel.Error);
        logged.EventId.Should().Be(eventId);
        logged.Text.Should().Contain(stage).And.Contain(errorType.FullName);
    }

    private static async Task<(Exception Error, Activity? Span)> CaptureMiddlewareFailureAsync(Func<Task> invoke,
        ILogger<ExceptionMiddleware>? logger = null)
    {
        var middleware = new ExceptionMiddleware(logger ?? NullLogger<ExceptionMiddleware>.Instance,
            ProductionFactory());
        // Ask is an HTTP function. Without a request the middleware would report no status and rethrow (AB#1234).
        var outer = new TestFunctionContext
        {
            FunctionDefinitionValue = Mock.Of<FunctionDefinition>(),
            TraceContextValue = Mock.Of<TraceContext>(),
        };
        outer.CreateMockHttpRequest();
        var published = outer.RecordInvocationResult();
        Activity? span = null;
        Exception? captured = null;
        await middleware.Invoke(outer, async _ =>
        {
            span = Activity.Current;
            try
            {
                await invoke();
            }
            catch (Exception error)
            {
                captured = error;
                throw;
            }
        });
        captured.Should().NotBeNull();
        var response = published().Should().BeAssignableTo<HttpResponseData>().Subject;
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body, leaveOpen: true);
        (await reader.ReadToEndAsync()).Should().NotBeEmpty().And.NotContain(Marker);
        return (captured!, span);
    }

    private static ActivityListener CaptureMiddlewareSpans()
    {
        var telemetry = new TelemetryTestScope();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MiddlewareTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static ActivityListener CaptureAskSpans(List<Activity> spans, bool failStop = false)
    {
        var telemetry = new TelemetryTestScope();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                telemetry.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (!telemetry.IsCurrent) return;
                if (activity.OperationName != AiAskMultimodalTelemetry.SpanName) return;
                spans.Add(activity);
                if (failStop) throw new IOException(Marker);
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static SerializationFactory ProductionFactory()
    {
        var configuration = new ConfigurationBuilder().Build();
        return new SerializationFactory(configuration, TestHost.Named("Production"), NullLogger<SerializationFactory>.Instance);
    }

    private static async Task<(AiAskMultimodalFunction, HttpRequestData, TestFunctionContext)> CreateAskAsync(
        IChatClientFactory factory, bool allowAttachments = false,
        ILogger<AiMultimodalAskService>? serviceLogger = null, ILogger<AiAskMultimodalFunction>? functionLogger = null,
        ILogger<AiAskAttachmentGate>? gateLogger = null)
    {
        var context = new TestFunctionContext { FunctionDefinitionValue = Mock.Of<FunctionDefinition>() }
            .WithAuthentication(Guid.NewGuid(), null, null, ClientManagementTelemetry.RoleAdvisor);
        using var form = new MultipartFormDataContent(Marker);
        form.Add(new StringContent("Describe the file."), MultimodalRequestParser.QuestionFieldName);
        var image = new ByteArrayContent([1, 2, 3]);
        image.Headers.ContentType = new(MediaTypeNames.Image.Png);
        form.Add(image, MultimodalRequestParser.AttachmentFieldName, Marker);
        var body = new MemoryStream(await form.ReadAsByteArrayAsync());
        var mockRequest = context.CreateMockHttpRequest();
        mockRequest.SetupGet(r => r.Body).Returns(body);
        var request = mockRequest.Object;
        request.Headers.Add(HttpHeaderNames.ContentType, form.Headers.ContentType!.ToString());
        var options = Options.Create(new AiAskMultimodalOptions { AllowAttachments = allowAttachments.ToString() });
        var gate = new AiAskAttachmentGate(options, gateLogger ?? NullLogger<AiAskAttachmentGate>.Instance);
        var service = new AiMultimodalAskService(factory,
            new AttachmentVisionRoutingPredicate(), gate, serviceLogger ?? NullLogger<AiMultimodalAskService>.Instance);
        var function = new AiAskMultimodalFunction(functionLogger ?? NullLogger<AiAskMultimodalFunction>.Instance,
            service, new MultimodalRequestParser(options));

        return (function, request, context);
    }

    // Records the rendered message, structured values and any exception. Scopes are not captured: the API doesn't
    // create or export any (IncludeScopes is unset).
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        internal List<(LogLevel Level, int EventId, string Text)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? string.Join(' ', pairs.Select(p => $"{p.Key}={p.Value}"))
                : string.Empty;
            Entries.Add((logLevel, eventId.Id, $"{formatter(state, exception)} {values} {exception}"));
        }
    }
}
