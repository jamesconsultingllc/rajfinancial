using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

/// <summary>
/// Unit tests for <see cref="AttachmentVisionRoutingPredicate"/> (AB#688).
/// </summary>
public class AttachmentVisionRoutingPredicateTests
{
    private readonly AttachmentVisionRoutingPredicate _sut = new();

    [Fact]
    public void Decide_returns_Chat_when_no_attachments()
    {
        _sut.Decide([]).Should().Be(AiCapabilityProfile.Chat);
    }

    [Fact]
    public void Decide_returns_Vision_when_one_image_attachment()
    {
        AiMultimodalAttachment[] attachments =
        [
            new(FileName: "screenshot.png", MediaType: "image/png", Bytes: new byte[] { 1, 2, 3 }),
        ];

        _sut.Decide(attachments).Should().Be(AiCapabilityProfile.Vision);
    }

    [Fact]
    public void Decide_returns_Vision_when_pdf_attachment()
    {
        AiMultimodalAttachment[] attachments =
        [
            new(FileName: "statement.pdf", MediaType: "application/pdf", Bytes: new byte[] { 1, 2, 3 }),
        ];

        _sut.Decide(attachments).Should().Be(AiCapabilityProfile.Vision);
    }

    [Fact]
    public void Decide_returns_Vision_when_mixed_attachments()
    {
        AiMultimodalAttachment[] attachments =
        [
            new(FileName: "a.png", MediaType: "image/png", Bytes: new byte[] { 1 }),
            new(FileName: "b.pdf", MediaType: "application/pdf", Bytes: new byte[] { 2 }),
        ];

        _sut.Decide(attachments).Should().Be(AiCapabilityProfile.Vision);
    }

    [Fact]
    public void Decide_throws_on_null_attachments()
    {
        Action act = () => _sut.Decide(null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
