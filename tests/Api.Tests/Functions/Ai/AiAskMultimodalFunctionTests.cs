using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Mime;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Moq;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Functions.Ai;

// Sampling the middleware source is process-wide and must not affect unrelated middleware tests.
[CollectionDefinition(nameof(AskMiddlewareTelemetryCollection), DisableParallelization = true)]
public sealed class AskMiddlewareTelemetryCollection;

[Collection(nameof(AskMiddlewareTelemetryCollection))]
public class AiAskMultimodalFunctionTests
{
    private const string Marker = "synthetic-attachment-marker";

    [Theory]
    [InlineData(null)]
    [InlineData("*/*")]
    [InlineData(SerializationFactory.JsonContentType)]
    [InlineData(SerializationFactory.MemoryPackContentType)]
    [InlineData($"{MediaTypeNames.Multipart.FormData}; boundary={Marker}")]
    public async Task Disabled_attachment_propagates_to_JSON_error_middleware_even_in_production(string? accept)
    {
        var serviceLog = new Mock<ILogger<AiMultimodalAskService>>(MockBehavior.Strict);
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object,
            serviceLogger: serviceLog.Object);
        if (accept is not null) request.Headers.Add(HeaderNames.Accept, accept);
        var logger = new Mock<ILogger<ContentNegotiationMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var negotiation = new ContentNegotiationMiddleware(logger.Object, ProductionFactory());
        var validation = new ValidationMiddleware(NullLogger<ValidationMiddleware>.Instance);
        using var listener = CaptureMiddlewareSpans();
        Activity? negotiationSpan = null;

        var act = () => negotiation.Invoke(context, ctx =>
        {
            negotiationSpan = Activity.Current;
            return validation.Invoke(ctx, inner => function.Ask(request, inner));
        });

        var refusal = (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which;
        refusal.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        context.Items[FunctionContextKeys.ResponseContentType].Should().Be(SerializationFactory.JsonContentType);
        context.Items[FunctionContextKeys.RequestContentType].Should().Be(MediaTypeNames.Multipart.FormData);
        negotiationSpan!.GetTagItem(MiddlewareTelemetry.RequestContentTypeTag).Should().Be(MediaTypeNames.Multipart.FormData);
        negotiationSpan.GetTagItem(MiddlewareTelemetry.ResponseContentTypeTag).Should().Be(SerializationFactory.JsonContentType);
        var log = logger.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log)).Which;
        log.Arguments[2].ToString().Should().NotContain(Marker);
    }

    [Fact]
    public async Task Unsupported_content_type_does_not_expose_metadata_to_logs_or_tracing()
    {
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object);
        request.Headers.Remove(HttpHeaderNames.ContentType);
        request.Headers.Add(HttpHeaderNames.ContentType, $"{MediaTypeNames.Application.Pdf}; name=\"{Marker}\"");
        var negotiationLog = new Mock<ILogger<ContentNegotiationMiddleware>>();
        var validationLog = new Mock<ILogger<ValidationMiddleware>>();
        negotiationLog.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        validationLog.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var negotiation = new ContentNegotiationMiddleware(negotiationLog.Object, ProductionFactory());
        var validation = new ValidationMiddleware(validationLog.Object);
        using var listener = CaptureMiddlewareSpans();
        Activity? span = null;
        HttpResponseData? result = null;

        await negotiation.Invoke(context, ctx =>
        {
            span = Activity.Current;
            return validation.Invoke(ctx, async inner => { result = await function.Ask(request, inner); });
        });

        result!.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        result.Headers.GetValues(HttpHeaderNames.ContentType).Single().Should().StartWith(SerializationFactory.JsonContentType);
        span!.GetTagItem(MiddlewareTelemetry.RequestContentTypeTag).Should().NotBeNull()
            .And.BeOfType<string>().Which.Should().NotContain(Marker);
        var logs = negotiationLog.Invocations.Concat(validationLog.Invocations)
            .Where(call => call.Method.Name == nameof(ILogger.Log)).Select(call => call.Arguments[2].ToString());
        logs.Should().HaveCount(2).And.NotContain(message => message!.Contains(Marker));
    }

    [Fact]
    public async Task Empty_multipart_body_returns_a_JSON_malformed_request_error_in_production()
    {
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object,
            emptyBody: true);
        var negotiation = new ContentNegotiationMiddleware(NullLogger<ContentNegotiationMiddleware>.Instance,
            ProductionFactory());
        HttpResponseData? result = null;

        await negotiation.Invoke(context, async ctx => { result = await function.Ask(request, ctx); });

        result!.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        result.Headers.GetValues(HttpHeaderNames.ContentType).Single().Should().StartWith(SerializationFactory.JsonContentType);
        result.Body.Position = 0;
        using var error = await JsonDocument.ParseAsync(result.Body);
        error.RootElement.GetProperty("code").GetString().Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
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
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be("AI_ASK_CANCELED");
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
        var logger = new Mock<ILogger<ExceptionMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var middleware = new ExceptionMiddleware(logger.Object, Mock.Of<ISerializationFactory>());
        var outer = new TestFunctionContext { FunctionDefinitionValue = Mock.Of<FunctionDefinition>() };
        Activity? span = null;

        await middleware.Invoke(outer, _ =>
        {
            span = Activity.Current;
            return function.Ask(request, context);
        });

        span!.GetTagItem(MiddlewareTelemetry.HttpStatusCodeTag).Should().Be((int)status);
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(expectedCode);
        var log = logger.Invocations.Should().ContainSingle(i => i.Method.Name == nameof(ILogger.Log)).Which;
        log.Arguments[2].ToString().Should().NotContain(Marker);
        var safe = log.Arguments[3].Should().BeAssignableTo<Exception>().Which;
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
        var logger = new Mock<ILogger<AiAskMultimodalFunction>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var (function, request, context) = await CreateAskAsync(AnsweringFactory(), allowAttachments: true,
            functionLogger: logger.Object);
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
        error.ToString().Should().NotContain(Marker);
        var tags = outcomes.Should().ContainSingle().Which;
        tags[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        tags[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
        var diagnostic = logger.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log)).Which;
        diagnostic.Arguments[3].Should().BeNull();
        var fields = diagnostic.Arguments[2].Should().BeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>().Which;
        fields.Where(f => f.Key != "{OriginalFormat}").Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["FailureKind"] = AiAskMultimodalTelemetry.AnswerResponse, ["ErrorType"] = failure.GetType().FullName,
            });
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

        var response = await function.Ask(request, context);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Body.Length.Should().BePositive();
        var span = spans.Should().ContainSingle().Which;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().Be(ambient.UserId.ToString());
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().Be(ambient.TenantId.ToString());
        var tags = outcomes.Should().ContainSingle().Which;
        tags[AiAskMultimodalTelemetry.TagOutcome].Should().Be(AiAskMultimodalTelemetry.OutcomeSuccess);
        tags[AiAskMultimodalTelemetry.TagCapabilityProfile].Should().Be(nameof(AiCapabilityProfile.Vision));
        tags[AiAskMultimodalTelemetry.TagAttachmentCount].Should().Be(1);
        tags[AiAskMultimodalTelemetry.TagAttachmentKinds].Should().Be("image");
    }

    private static IChatClientFactory AnsweringFactory()
    {
        var client = new Mock<IChatClient>();
        client.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            """{"answer":"ok","question":"Describe the file.","citations":[]}""")));
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision)).Returns(client.Object);
        return factory.Object;
    }

    private static MeterListener CaptureOutcomes(List<Dictionary<string, object?>> outcomes)
    {
        var listener = new MeterListener();
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => outcomes.Add(tags.ToArray().ToDictionary()));
        listener.EnableMeasurementEvents(AiAskMultimodalTelemetry.Requests);
        listener.Start();
        return listener;
    }

    [Theory]
    [InlineData(false, AiAskMultimodalTelemetry.Parsing)]
    [InlineData(true, AiAskMultimodalTelemetry.RejectionResponse)]
    public async Task Unexpected_request_failures_record_only_stage_and_type(bool failResponse, string stage)
    {
        var logger = new Mock<ILogger<AiAskMultimodalFunction>>();
        logger.Setup(l => l.IsEnabled(LogLevel.Error)).Returns(true);
        var (function, request, context) = await CreateAskAsync(new Mock<IChatClientFactory>(MockBehavior.Strict).Object,
            functionLogger: logger.Object);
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
        outcomes.Should().ContainSingle().Which[AiAskMultimodalTelemetry.TagErrorCode].Should().Be(MiddlewareErrorCodes.InternalError);
        var diagnostic = logger.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log)).Which;
        diagnostic.Arguments[3].Should().BeNull();
        var fields = diagnostic.Arguments[2].Should().BeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>().Which;
        fields.Where(f => f.Key != "{OriginalFormat}").Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["FailureKind"] = stage, ["ErrorType"] = failure.GetType().FullName });
    }

    [Theory]
    [InlineData(true, false, AiAskMultimodalTelemetry.ClientResolution)]
    [InlineData(false, false, AiAskMultimodalTelemetry.ChatPipeline)]
    [InlineData(false, true, AiAskMultimodalTelemetry.ChatPipeline)]
    public async Task Ask_failures_preserve_stage_without_exposing_request_data_to_exception_middleware(
        bool failResolution, bool timeout, string expectedStage)
    {
        Exception failure = timeout ? new TaskCanceledException(Marker) : new HttpRequestException(Marker);
        var client = new Mock<IChatClient>();
        client.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
                It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        var factory = new Mock<IChatClientFactory>();
        var resolution = factory.Setup(f => f.GetClient(AiCapabilityProfile.Vision));
        if (failResolution) resolution.Throws(failure);
        else resolution.Returns(client.Object);
        var serviceLog = new Mock<ILogger<AiMultimodalAskService>>();
        serviceLog.Setup(l => l.IsEnabled(LogLevel.Error)).Returns(true);
        var (function, request, context) = await CreateAskAsync(factory.Object, allowAttachments: true,
            serviceLogger: serviceLog.Object);
        var outcomes = new List<long>();
        using var meter = new MeterListener();
        meter.SetMeasurementEventCallback<long>((_, value, _, _) => outcomes.Add(value));
        meter.EnableMeasurementEvents(AiAskMultimodalTelemetry.Requests);
        meter.Start();
        var logger = new Mock<ILogger<ExceptionMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var middleware = new ExceptionMiddleware(logger.Object, Mock.Of<ISerializationFactory>());
        // Capture the outer invocation's telemetry and logs without serializing another HTTP response.
        var outer = new TestFunctionContext { FunctionDefinitionValue = Mock.Of<FunctionDefinition>() };
        using var invocation = new Activity(nameof(Ask_failures_preserve_stage_without_exposing_request_data_to_exception_middleware)).Start();

        await middleware.Invoke(outer, _ => function.Ask(request, context));

        client.Verify(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(),
            It.IsAny<CancellationToken>()), failResolution ? Times.Never() : Times.Once());
        outcomes.Should().Equal(1L);
        var diagnostic = serviceLog.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log)).Which;
        diagnostic.Arguments[3].Should().BeNull();
        var fields = diagnostic.Arguments[2].Should().BeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>().Which;
        fields.Where(f => f.Key != "{OriginalFormat}").Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["FailureKind"] = expectedStage, ["ErrorType"] = failure.GetType().FullName });
        var log = logger.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log)).Which;
        var error = log.Arguments[3].Should().BeAssignableTo<Exception>().Which;
        error.Should().BeOfType(timeout ? typeof(TimeoutException) : typeof(InvalidOperationException));
        error.ToString().Should().NotContain(Marker);
        error.Message.Should().NotContainEquivalentOf("provider");
        log.Arguments[2].ToString().Should().NotContain(Marker);
        invocation.Status.Should().Be(ActivityStatusCode.Error);
        invocation.Events.SelectMany(e => e.Tags).Should().NotContain(
            t => t.Value != null && t.Value.ToString()!.Contains(Marker));
    }

    private static ActivityListener CaptureMiddlewareSpans()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MiddlewareTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static ActivityListener CaptureAskSpans(List<Activity> spans)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source == AiAskMultimodalTelemetry.ActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == AiAskMultimodalTelemetry.SpanName) spans.Add(activity);
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static SerializationFactory ProductionFactory()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AZURE_FUNCTIONS_ENVIRONMENT"] = "Production",
        }).Build();
        return new SerializationFactory(configuration, NullLogger<SerializationFactory>.Instance);
    }

    private static async Task<(AiAskMultimodalFunction, HttpRequestData, TestFunctionContext)> CreateAskAsync(
        IChatClientFactory factory, bool allowAttachments = false, bool emptyBody = false,
        ILogger<AiMultimodalAskService>? serviceLogger = null, ILogger<AiAskMultimodalFunction>? functionLogger = null)
    {
        var context = new TestFunctionContext { FunctionDefinitionValue = Mock.Of<FunctionDefinition>() }
            .WithAuthentication(Guid.NewGuid(), null, null, ClientManagementTelemetry.RoleAdvisor);
        using var form = new MultipartFormDataContent(Marker);
        form.Add(new StringContent("Describe the file."), MultimodalRequestParser.QuestionFieldName);
        var image = new ByteArrayContent([1, 2, 3]);
        image.Headers.ContentType = new(MediaTypeNames.Image.Png);
        form.Add(image, MultimodalRequestParser.AttachmentFieldName, Marker);
        var body = new MemoryStream(emptyBody ? [] : await form.ReadAsByteArrayAsync());
        var mockRequest = context.CreateMockHttpRequest();
        mockRequest.SetupGet(r => r.Body).Returns(body);
        var request = mockRequest.Object;
        request.Headers.Add(HttpHeaderNames.ContentType, form.Headers.ContentType!.ToString());
        var options = Options.Create(new AiAskMultimodalOptions { AllowAttachments = allowAttachments.ToString() });
        var gate = new AiAskAttachmentGate(options, NullLogger<AiAskAttachmentGate>.Instance);
        var service = new AiMultimodalAskService(factory,
            new AttachmentVisionRoutingPredicate(), gate, serviceLogger ?? NullLogger<AiMultimodalAskService>.Instance);
        var function = new AiAskMultimodalFunction(functionLogger ?? NullLogger<AiAskMultimodalFunction>.Instance,
            service, new MultimodalRequestParser(options));

        return (function, request, context);
    }
}
