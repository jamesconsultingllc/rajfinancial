using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

public class AiMultimodalAskServiceTests
{
    private const string ValidJson = """
        { "answer": "ok", "question": "q", "citations": [] }
        """;

    private sealed class StubChatClient : IChatClient
    {
        public string ResponseText { get; init; } = string.Empty;
        public IList<ChatMessage>? LastMessages { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages.ToList();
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
        Create(string responseText = ValidJson)
    {
        var client = new StubChatClient { ResponseText = responseText };
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(It.IsAny<AiCapabilityProfile>())).Returns(client);

        var svc = new AiMultimodalAskService(
            factory.Object,
            new AttachmentVisionRoutingPredicate(),
            NullLogger<AiMultimodalAskService>.Instance);
        return (svc, client, factory);
    }

    [Fact]
    public async Task AskAsync_with_no_attachments_resolves_chat_profile()
    {
        var (svc, _, factory) = Create();
        var req = new AiMultimodalAskRequest { Question = "hi", Attachments = [] };

        await svc.AskAsync(req, CancellationToken.None);

        factory.Verify(f => f.GetClient(AiCapabilityProfile.Chat), Times.Once);
        factory.Verify(f => f.GetClient(AiCapabilityProfile.Vision), Times.Never);
    }

    [Fact]
    public async Task AskAsync_with_image_attachment_resolves_vision_profile()
    {
        var (svc, _, factory) = Create();
        var req = new AiMultimodalAskRequest
        {
            Question = "What is this?",
            Attachments = [new AiMultimodalAttachment("a.png", "image/png", new byte[] { 1, 2, 3 })],
        };

        await svc.AskAsync(req, CancellationToken.None);

        factory.Verify(f => f.GetClient(AiCapabilityProfile.Vision), Times.Once);
        factory.Verify(f => f.GetClient(AiCapabilityProfile.Chat), Times.Never);
    }

    [Fact]
    public async Task AskAsync_builds_user_message_with_text_and_data_parts()
    {
        var (svc, client, _) = Create();
        var req = new AiMultimodalAskRequest
        {
            Question = "summarize",
            Attachments =
            [
                new AiMultimodalAttachment("a.png", "image/png", new byte[] { 1, 2 }),
                new AiMultimodalAttachment("b.pdf", "application/pdf", new byte[] { 3, 4, 5 }),
            ],
        };

        await svc.AskAsync(req, CancellationToken.None);

        var userMsg = client.LastMessages!.Single(m => m.Role == ChatRole.User);
        userMsg.Contents.Should().HaveCount(3);
        userMsg.Contents[0].Should().BeOfType<TextContent>().Which.Text.Should().Be("summarize");
        userMsg.Contents[1].Should().BeOfType<DataContent>().Which.MediaType.Should().Be("image/png");
        userMsg.Contents[2].Should().BeOfType<DataContent>().Which.MediaType.Should().Be("application/pdf");
    }

    [Fact]
    public async Task AskAsync_must_not_set_bypass_citation_validation_key()
    {
        // AC8 architectural guard mirroring AiAskServiceTests: AiMultimodalAskService
        // must never opt out of citation validation. Capture ChatOptions and assert
        // the bypass key is absent.
        ChatOptions? capturedOptions = null;
        var capturingClient = new Mock<IChatClient>();
        capturingClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (_, opts, _) => capturedOptions = opts)
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, ValidJson)));

        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient(It.IsAny<AiCapabilityProfile>())).Returns(capturingClient.Object);
        var svc = new AiMultimodalAskService(
            factory.Object,
            new AttachmentVisionRoutingPredicate(),
            NullLogger<AiMultimodalAskService>.Instance);

        await svc.AskAsync(
            new AiMultimodalAskRequest { Question = "Q?", Attachments = [] },
            CancellationToken.None);

        capturedOptions.Should().NotBeNull();
        var bypassPresent = capturedOptions!.AdditionalProperties is not null
            && capturedOptions.AdditionalProperties.ContainsKey(AiSafetyErrorCodes.BypassCitationValidationKey);
        bypassPresent.Should().BeFalse(
            "AiMultimodalAskService must never bypass citation validation");
    }

    [Fact]
    public void ClassifyKinds_returns_image_for_image_only()
    {
        AiMultimodalAttachment[] att = [new("a.png", "image/png", new byte[] { 1 })];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("image");
    }

    [Fact]
    public void ClassifyKinds_returns_pdf_for_pdf_only()
    {
        AiMultimodalAttachment[] att = [new("a.pdf", "application/pdf", new byte[] { 1 })];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("pdf");
    }

    [Fact]
    public void ClassifyKinds_returns_image_plus_pdf_for_mixed()
    {
        AiMultimodalAttachment[] att =
        [
            new("a.png", "image/png", new byte[] { 1 }),
            new("b.pdf", "application/pdf", new byte[] { 2 }),
        ];
        AiMultimodalAskService.ClassifyKinds(att).Should().Be("image+pdf");
    }

    [Fact]
    public void ClassifyKinds_returns_none_for_empty()
    {
        AiMultimodalAskService.ClassifyKinds([]).Should().Be("none");
    }
}
