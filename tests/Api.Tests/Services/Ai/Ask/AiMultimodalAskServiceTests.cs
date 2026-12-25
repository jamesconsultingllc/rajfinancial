using System.Diagnostics;
using System.Net.Mime;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Api.Tests.Observability;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

[Collection(AiTestCollections.ToolTelemetry)]
public class AiMultimodalAskServiceTests
{
    private const string ValidJson = """
        { "answer": "ok", "question": "q", "citations": [] }
        """;

    private const string ExceptionEventName = "exception";

    // Fictional marker; it must never surface in the refusal's tags or exception.
    private const string AttachmentFileName = "fictional-marker-7f3a.png";

    private static AiAskMultimodalOptions AttachmentsAllowed() => new() { AllowAttachments = bool.TrueString };

    private sealed class StubChatClient : IChatClient
    {
        public string ResponseText { get; init; } = string.Empty;
        public IList<ChatMessage>? LastMessages { get; private set; }
        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages.ToList();
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static (AiMultimodalAskService svc, StubChatClient client, Mock<IChatClientFactory> factory)
        Create(AiAskMultimodalOptions? options = null, ILogger<AiAskAttachmentGate>? logger = null)
    {
        var client = new StubChatClient { ResponseText = ValidJson };
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(It.IsAny<AiCapabilityProfile>())).Returns(client);

        var svc = new AiMultimodalAskService(
            factory.Object,
            new AttachmentVisionRoutingPredicate(),
            new AiAskAttachmentGate(Options.Create(options ?? new AiAskMultimodalOptions()),
                logger ?? NullLogger<AiAskAttachmentGate>.Instance),
            NullLogger<AiMultimodalAskService>.Instance);
        return (svc, client, factory);
    }

    [Fact]
    public void Gate_warns_at_initialization_only_when_enabled()
    {
        var logger = new Mock<ILogger<AiAskAttachmentGate>>();
        logger.Setup(l => l.IsEnabled(LogLevel.Warning)).Returns(true);
        Create(logger: logger.Object);
        logger.Invocations.Should().BeEmpty();

        Create(AttachmentsAllowed(), logger.Object);

        logger.Invocations.Should().ContainSingle(call => call.Method.Name == nameof(ILogger.Log));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_setting_and_attachment_refusal_survive_failed_warning_writes(bool denied)
    {
        Exception failure = denied ? new UnauthorizedAccessException() : new IOException();
        var logger = new FailingWarningLogger<AiAskAttachmentGate>(failure);
        var invalid = new AiAskMultimodalOptions { AllowAttachments = "invalid" };

        var gate = new AiAskAttachmentGate(Options.Create(invalid), logger);
        logger.WriteAttempts.Should().Be(1);
        gate.EnsureAllowed(0);
        var withFile = () => gate.EnsureAllowed(1);

        withFile.Should().Throw<AiSafetyInvariantViolationException>().Which.ErrorCode
            .Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        logger.WriteAttempts.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_opt_in_fails_construction_when_the_activation_warning_write_fails(bool denied)
    {
        Exception failure = denied ? new UnauthorizedAccessException() : new IOException();
        var logger = new FailingWarningLogger<AiAskAttachmentGate>(failure);

        var create = () => new AiAskAttachmentGate(Options.Create(AttachmentsAllowed()), logger);

        create.Should().Throw<Exception>().Which.Should().BeSameAs(failure);
        logger.WriteAttempts.Should().Be(1);
    }

    [Fact]
    public void Explicit_opt_in_cannot_start_when_the_activation_warning_throws()
    {
        var logger = new Mock<ILogger<AiAskAttachmentGate>>();
        logger.Setup(l => l.IsEnabled(LogLevel.Warning)).Throws(new IOException());

        var create = () => Create(AttachmentsAllowed(), logger.Object);

        create.Should().Throw<IOException>();
    }

    [Fact]
    public async Task AskAsync_uses_the_same_attachment_snapshot_for_the_gate_and_the_provider()
    {
        var (svc, client, factory) = Create();
        var attachments = new List<AiMultimodalAttachment>();
        var request = new AiMultimodalAskRequest { Question = "hi", Attachments = attachments };
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Chat))
            .Callback(() => attachments.Add(new AiMultimodalAttachment(AttachmentFileName,
                MediaTypeNames.Image.Png, new byte[] { 1 })))
            .Returns(client);

        await svc.AskAsync(request, CancellationToken.None);

        attachments.Should().ContainSingle();
        client.LastMessages!.Single(m => m.Role == ChatRole.User).Contents
            .Should().ContainSingle().Which.Should().BeOfType<TextContent>();
    }

    [Fact]
    public async Task AskAsync_text_only_reaches_chat_profile_while_attachment_gate_is_off()
    {
        CrossCuttingActivityEnricher.Register();
        var ambient = new AmbientRequestContextValue(Guid.NewGuid(), Guid.NewGuid(), null, null, null);
        using var scope = AmbientRequestContext.Push(ambient);
        var captured = new List<Activity>();
        using var listener = CaptureAskSpans(captured);
        var (svc, _, factory) = Create();
        var req = new AiMultimodalAskRequest { Question = "hi", Attachments = [] };

        var answer = await svc.AskAsync(req, CancellationToken.None);

        answer.Answer.Should().Be("ok");
        var span = captured.Should().ContainSingle().Which;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().Be(ambient.UserId.ToString());
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().Be(ambient.TenantId.ToString());
        factory.Verify(f => f.GetClient(AiCapabilityProfile.Chat), Times.Once);
        factory.Verify(f => f.GetClient(AiCapabilityProfile.Vision), Times.Never);
    }

    [Theory]
    [InlineData(MediaTypeNames.Image.Png)]
    [InlineData(MediaTypeNames.Image.Jpeg)]
    [InlineData(MediaTypeNames.Image.Gif)]
    [InlineData(MediaTypeNames.Image.Webp)]
    [InlineData(MediaTypeNames.Application.Pdf)]
    public async Task AskAsync_with_attachment_is_refused_before_the_provider_while_attachment_gate_is_off(
        string mediaType)
    {
        var (svc, client, factory) = Create();
        var req = new AiMultimodalAskRequest
        {
            Question = "What is in this file?",
            Attachments = [new AiMultimodalAttachment(AttachmentFileName, mediaType, new byte[] { 1, 2, 3 })],
        };

        var act = () => svc.AskAsync(req, CancellationToken.None);

        var refusal = (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which;
        refusal.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        refusal.Message.Should().NotContain(AttachmentFileName).And.NotContain(mediaType);
        factory.Verify(f => f.GetClient(It.IsAny<AiCapabilityProfile>()), Times.Never);
        client.LastMessages.Should().BeNull();
    }

    [Fact]
    public async Task AskAsync_attachment_refusal_is_tagged_without_attachment_content()
    {
        CrossCuttingActivityEnricher.Register();
        var ambient = new AmbientRequestContextValue(Guid.NewGuid(), Guid.NewGuid(), null, null, null);
        using var scope = AmbientRequestContext.Push(ambient);
        var (svc, _, _) = Create();
        var req = new AiMultimodalAskRequest
        {
            Question = "What is in this file?",
            Attachments = [new AiMultimodalAttachment(AttachmentFileName, MediaTypeNames.Image.Png, new byte[] { 1, 2, 3 })],
        };
        var captured = new List<Activity>();
        using var listener = CaptureAskSpans(captured);

        var act = () => svc.AskAsync(req, CancellationToken.None);

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        var span = captured.Should().ContainSingle().Subject;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().BeNull();
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().BeNull();
        AmbientRequestContext.Current.Should().BeSameAs(ambient);
        span.GetTagItem(AiAskMultimodalTelemetry.TagOutcome).Should().Be(AiAskMultimodalTelemetry.OutcomeRejected);
        span.GetTagItem(AiAskMultimodalTelemetry.TagErrorCode).Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        span.GetTagItem(AiAskMultimodalTelemetry.TagAttachmentCount).Should().Be(1);
        span.GetTagItem(AiAskMultimodalTelemetry.TagAttachmentKinds).Should().BeNull();
        span.GetTagItem(AiAskMultimodalTelemetry.TagCapabilityProfile).Should().BeNull();
        var recordedValues = span.TagObjects
            .Concat(span.Events.SelectMany(e => e.Tags))
            .Select(t => t.Value?.ToString() ?? string.Empty);
        recordedValues.Should().NotContain(v => v.Contains(AttachmentFileName) || v.Contains(req.Question));
    }

    [Fact]
    public async Task AskAsync_handled_client_error_is_not_a_server_error()
    {
        var (svc, _, factory) = Create();
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Chat)).Throws(new ForbiddenException());
        var captured = new List<Activity>();
        using var listener = CaptureAskSpans(captured);

        var act = () => svc.AskAsync(new AiMultimodalAskRequest { Question = "hi", Attachments = [] }, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        var span = captured.Should().ContainSingle().Which;
        span.Status.Should().Be(ActivityStatusCode.Unset);
        span.Events.Should().ContainSingle(e => e.Name == ExceptionEventName);
    }

    [Fact]
    public async Task AskAsync_marks_client_resolution_failure_without_tracing_the_exception_message()
    {
        CrossCuttingActivityEnricher.Register();
        var ambient = new AmbientRequestContextValue(Guid.NewGuid(), Guid.NewGuid(), null, null, null);
        using var scope = AmbientRequestContext.Push(ambient);
        var (svc, _, factory) = Create();
        const string marker = "synthetic-provider-marker";
        Activity? child = null;
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Chat))
            .Callback(() =>
            {
                using var activity = AiAskMultimodalTelemetry.ActivitySource!.StartActivity("Test.ResolveClient");
                child = activity;
            })
            .Throws(new InvalidOperationException(marker));
        var captured = new List<Activity>();
        using var listener = CaptureAskSpans(captured);

        var act = () => svc.AskAsync(new AiMultimodalAskRequest { Question = "hi", Attachments = [] }, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        var span = captured.Should().ContainSingle().Subject;
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().BeNull();
        span.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().BeNull();
        child!.ParentId.Should().Be(span.Id);
        child.GetTagItem(CrossCuttingActivityEnricher.TagUserId).Should().Be(ambient.UserId.ToString());
        child.GetTagItem(CrossCuttingActivityEnricher.TagUserTenantId).Should().Be(ambient.TenantId.ToString());
        AmbientRequestContext.Current.Should().BeSameAs(ambient);
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.GetTagItem(AiAskMultimodalTelemetry.TagFailureStage).Should().Be(AiAskMultimodalTelemetry.ClientResolution);
        span.StatusDescription.Should().Be(nameof(InvalidOperationException));
        var failure = span.Events.Should().ContainSingle(e => e.Name == ExceptionEventName).Which;
        failure.Tags.Where(tag => tag.Key != "exception.stacktrace").Should().BeEquivalentTo(
        [
            new KeyValuePair<string, object?>(MiddlewareTelemetry.ExceptionTypeTag, typeof(InvalidOperationException).FullName),
            new KeyValuePair<string, object?>("exception.message", typeof(InvalidOperationException).FullName),
        ]);
        span.TagObjects.Concat(span.Events.SelectMany(e => e.Tags))
            .Should().NotContain(t => t.Value != null && t.Value.ToString()!.Contains(marker));
    }

    [Theory]
    [InlineData(true, ActivityStatusCode.Unset)]
    [InlineData(false, ActivityStatusCode.Error)]
    public async Task AskAsync_only_treats_caller_cancellation_as_cooperative(bool canceled, ActivityStatusCode status)
    {
        var (svc, _, factory) = Create();
        var token = new CancellationToken(canceled);
        factory.Setup(f => f.GetClient(AiCapabilityProfile.Chat)).Throws(new OperationCanceledException(token));
        var captured = new List<Activity>();
        using var listener = CaptureAskSpans(captured);

        var act = () => svc.AskAsync(new AiMultimodalAskRequest { Question = "hi", Attachments = [] }, token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        var span = captured.Should().ContainSingle().Which;
        span.Status.Should().Be(status);
        span.Events.Count(e => e.Name == ExceptionEventName).Should().Be(canceled ? 0 : 1);
    }

    private static ActivityListener CaptureAskSpans(List<Activity> captured)
    {
        var scope = new TelemetryTestScope();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                scope.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (scope.IsCurrent && activity.OperationName == AiAskMultimodalTelemetry.SpanName)
                {
                    captured.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    [Fact]
    public async Task AskAsync_with_image_attachment_resolves_vision_profile_when_attachments_are_allowed()
    {
        var (svc, _, factory) = Create(AttachmentsAllowed());
        var req = new AiMultimodalAskRequest
        {
            Question = "What is this?",
            Attachments = [new AiMultimodalAttachment("a.png", MediaTypeNames.Image.Png, new byte[] { 1, 2, 3 })],
        };

        await svc.AskAsync(req, CancellationToken.None);

        factory.Verify(f => f.GetClient(AiCapabilityProfile.Vision), Times.Once);
        factory.Verify(f => f.GetClient(AiCapabilityProfile.Chat), Times.Never);
    }

    [Fact]
    public async Task AskAsync_builds_user_message_with_text_and_data_parts()
    {
        var (svc, client, _) = Create(AttachmentsAllowed());
        var req = new AiMultimodalAskRequest
        {
            Question = "summarize",
            Attachments =
            [
                new AiMultimodalAttachment("a.png", MediaTypeNames.Image.Png, new byte[] { 1, 2 }),
                new AiMultimodalAttachment("b.pdf", MediaTypeNames.Application.Pdf, new byte[] { 3, 4, 5 }),
            ],
        };

        await svc.AskAsync(req, CancellationToken.None);

        var userMsg = client.LastMessages!.Single(m => m.Role == ChatRole.User);
        userMsg.Contents.Should().HaveCount(3);
        userMsg.Contents[0].Should().BeOfType<TextContent>().Which.Text.Should().Be("summarize");
        userMsg.Contents[1].Should().BeOfType<DataContent>().Which.MediaType.Should().Be(MediaTypeNames.Image.Png);
        userMsg.Contents[2].Should().BeOfType<DataContent>().Which.MediaType.Should().Be(MediaTypeNames.Application.Pdf);
    }

    [Fact]
    public async Task AskAsync_must_not_set_bypass_citation_validation_key()
    {
        var (svc, client, _) = Create();

        await svc.AskAsync(
            new AiMultimodalAskRequest { Question = "Q?", Attachments = [] },
            CancellationToken.None);

        client.LastOptions.Should().NotBeNull();
        var bypassPresent = client.LastOptions!.AdditionalProperties?.ContainsKey(
            AiSafetyErrorCodes.BypassCitationValidationKey) == true;
        bypassPresent.Should().BeFalse(
            "AiMultimodalAskService must never bypass citation validation");
    }

    [Fact]
    public void ClassifyKinds_returns_image_for_image_only()
    {
        AiMultimodalAttachment[] att = [new("a.png", MediaTypeNames.Image.Png, new byte[] { 1 })];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("image");
    }

    [Fact]
    public void ClassifyKinds_returns_pdf_for_pdf_only()
    {
        AiMultimodalAttachment[] att = [new("a.pdf", MediaTypeNames.Application.Pdf, new byte[] { 1 })];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("pdf");
    }

    [Fact]
    public void ClassifyKinds_returns_image_plus_pdf_for_mixed()
    {
        AiMultimodalAttachment[] att =
        [
            new("a.png", MediaTypeNames.Image.Png, new byte[] { 1 }),
            new("b.pdf", MediaTypeNames.Application.Pdf, new byte[] { 2 }),
        ];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("image+pdf");
    }

    [Fact]
    public void ClassifyKinds_returns_none_for_empty()
    {
        AiMultimodalAskService.ClassifyKinds([]).Should().Be("none");
    }
}
