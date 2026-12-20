using System.Net;
using System.Net.Mime;
using System.Text;
using FluentAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;
using static RajFinancial.Api.Functions.Ai.MultimodalRequestParser;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

public class MultimodalRequestParserTests
{
    private const string Boundary = "------------TestBoundary12345";

    private static MultimodalRequestParser CreateParser(
        long? maxAttachmentBytes = null,
        long? maxTotalBytes = null,
        int? maxAttachmentCount = null,
        bool allowAttachments = false)
    {
        var opts = new AiAskMultimodalOptions { AllowAttachments = allowAttachments.ToString() };
        if (maxAttachmentBytes.HasValue) opts.MaxAttachmentBytes = maxAttachmentBytes.Value;
        if (maxTotalBytes.HasValue) opts.MaxTotalBytes = maxTotalBytes.Value;
        if (maxAttachmentCount.HasValue) opts.MaxAttachmentCount = maxAttachmentCount.Value;
        return new MultimodalRequestParser(Options.Create(opts));
    }

    private static (HttpRequestData Request, FunctionContext Context) BuildRequest(string contentType, byte[] body)
    {
        var items = new Dictionary<object, object>();
        if (body.Length > 0)
        {
            // ContentNegotiationMiddleware drains the body into context.Items before the
            // parser runs; mirror that here so the parser sees the multipart bytes.
            items[FunctionContextKeys.RequestBodyBytes] = body;
            items[FunctionContextKeys.RequestContentType] = contentType;
        }

        var ctx = new Mock<FunctionContext>();
        ctx.SetupGet(c => c.Items).Returns(items);
        ctx.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        var req = new Mock<HttpRequestData>(ctx.Object);
        var headers = new HttpHeadersCollection { { HttpHeaderNames.ContentType, contentType } };
        req.SetupGet(r => r.Headers).Returns(headers);
        // request.Body is intentionally an empty stream — the real middleware leaves
        // it consumed; the parser must read from context.Items[RequestBodyBytes].
        req.SetupGet(r => r.Body).Returns(new MemoryStream(Array.Empty<byte>()));
        req.SetupGet(r => r.Url).Returns(new Uri("https://localhost/api/ai/ask/multimodal"));
        return (req.Object, ctx.Object);
    }

    private static (HttpRequestData Request, FunctionContext Context) BuildMultipartRequest(
        byte[] body, string boundary = Boundary) =>
        BuildRequest($"{MediaTypeNames.Multipart.FormData}; boundary=\"{boundary}\"", body);

    private static byte[] BuildMultipart(string boundary, params (string fieldName, string? fileName, string? contentType, byte[] body)[] parts)
    {
        var ms = new MemoryStream();
        using var writer = new StreamWriter(ms, Encoding.UTF8, leaveOpen: true) { NewLine = "\r\n" };
        foreach (var part in parts)
        {
            writer.WriteLine($"--{boundary}");
            if (part.fileName is null)
            {
                writer.WriteLine($"Content-Disposition: form-data; name=\"{part.fieldName}\"");
            }
            else
            {
                writer.WriteLine($"Content-Disposition: form-data; name=\"{part.fieldName}\"; filename=\"{part.fileName}\"");
            }
            if (part.contentType is not null)
            {
                writer.WriteLine($"Content-Type: {part.contentType}");
            }
            writer.WriteLine();
            writer.Flush();
            ms.Write(part.body, 0, part.body.Length);
            writer.WriteLine();
        }
        writer.WriteLine($"--{boundary}--");
        writer.Flush();
        return ms.ToArray();
    }

    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaTypeNames.Text.Plain}; charset=utf-8")]
    public async Task ParseAsync_with_question_only_succeeds_with_no_attachments(string? contentType)
    {
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, contentType, Encoding.UTF8.GetBytes("What is my balance?")));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Request!.Question.Should().Be("What is my balance?");
        result.Request.Attachments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("file.txt", MediaTypeNames.Text.Plain)]
    [InlineData("", null)]
    [InlineData(null, MediaTypeNames.Application.Pdf)]
    [InlineData(null, MediaTypeNames.Image.Png)]
    public async Task ParseAsync_rejects_file_parts_instead_of_forwarding_them_as_the_question(
        string? fileName, string? contentType)
    {
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, fileName, contentType, "synthetic-file-marker"u8.ToArray()));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
        result.Request.Should().BeNull();
    }

    [Theory]
    [InlineData("trailing-space ")]
    [InlineData("invalid#character")]
    public async Task ParseAsync_rejects_an_invalid_quoted_boundary_even_when_the_body_matches(string boundary)
    {
        var body = BuildMultipart(boundary, (QuestionFieldName, null, null, "hi"u8.ToArray()));
        var (req, ctx) = BuildMultipartRequest(body, boundary);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
        result.FailureMessage.Should().NotContain(boundary);
    }

    [Theory]
    [InlineData(70, true)]
    [InlineData(71, false)]
    [InlineData(4096, false)]
    public async Task ParseAsync_enforces_the_multipart_boundary_limit(int length, bool valid)
    {
        var boundary = new string('a', length);
        var body = BuildMultipart(boundary, (QuestionFieldName, null, null, "hi"u8.ToArray()));
        var (req, ctx) = BuildMultipartRequest(body, boundary);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().Be(valid);
        if (valid) return;
        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
        result.FailureMessage.Should().NotContain(boundary);
    }

    [Theory]
    [InlineData("invalid-header-marker\r\n\r\nbody")]
    [InlineData($"Content-Disposition: form-data; name=\"{QuestionFieldName}\"\r\n\r\ntruncated-marker")]
    public async Task ParseAsync_malformed_multipart_returns_a_fixed_error_without_throwing(string malformed)
    {
        var body = Encoding.UTF8.GetBytes($"--{Boundary}\r\n{malformed}");
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
        result.FailureMessage.Should().NotContain("marker");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParseAsync_counts_attachments_but_only_retains_files_when_enabled(bool allowAttachments)
    {
        var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("Describe this.")),
            (AttachmentFieldName, "tiny.png", MediaTypeNames.Image.Png, imageBytes));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser(allowAttachments: allowAttachments).ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Request!.Attachments.Should().HaveCount(1);
        result.Request.Attachments[0].MediaType.Should().Be(MediaTypeNames.Image.Png);
        result.Request.Attachments[0].FileName.Should().Be(allowAttachments ? "tiny.png" : null);
        result.Request.Attachments[0].Bytes.ToArray().Should().Equal(allowAttachments ? imageBytes : []);
    }

    [Fact]
    public async Task ParseAsync_with_unsupported_mime_returns_415()
    {
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("hi")),
            (AttachmentFieldName, "evil.exe", MediaTypeNames.Application.Octet, new byte[] { 1, 2, 3 }));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.UnsupportedMediaType);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskAttachmentUnsupportedMediaType);
        result.FailureMessage.Should().NotContain(MediaTypeNames.Application.Octet);
    }

    [Fact]
    public async Task ParseAsync_with_oversize_attachment_returns_413_too_large()
    {
        var big = new byte[100];
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("hi")),
            (AttachmentFieldName, "x.png", MediaTypeNames.Image.Png, big));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser(maxAttachmentBytes: 50).ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskAttachmentTooLarge);
    }

    [Fact]
    public async Task ParseAsync_with_total_payload_exceeded_returns_413_total()
    {
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("hi")),
            (AttachmentFieldName, "a.png", MediaTypeNames.Image.Png, new byte[40]),
            (AttachmentFieldName, "b.png", MediaTypeNames.Image.Png, new byte[40]));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser(maxAttachmentBytes: 100, maxTotalBytes: 60)
            .ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskTotalPayloadTooLarge);
    }

    [Fact]
    public async Task ParseAsync_with_too_many_attachments_returns_413_count()
    {
        var img = new byte[] { 1, 2, 3 };
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("hi")),
            (AttachmentFieldName, "a.png", MediaTypeNames.Image.Png, img),
            (AttachmentFieldName, "b.png", MediaTypeNames.Image.Png, img),
            (AttachmentFieldName, "c.png", MediaTypeNames.Image.Png, img));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser(maxAttachmentCount: 2).ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskAttachmentLimitExceeded);
    }

    [Fact]
    public async Task ParseAsync_without_question_returns_400_required()
    {
        var body = BuildMultipart(Boundary,
            (AttachmentFieldName, "a.png", MediaTypeNames.Image.Png, new byte[] { 1, 2, 3 }));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskQuestionRequired);
    }

    [Fact]
    public async Task ParseAsync_with_non_multipart_content_type_returns_400_malformed()
    {
        var (req, ctx) = BuildRequest(MediaTypeNames.Application.Json, Encoding.UTF8.GetBytes("{}"));

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
    }

    [Fact]
    public async Task ParseAsync_with_duplicate_question_parts_returns_400_malformed()
    {
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("first")),
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes("second")));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskMultimodalMalformedRequest);
    }

    [Fact]
    public async Task ParseAsync_with_question_at_max_length_succeeds()
    {
        var question = new string('a', MultimodalRequestParser.MaxQuestionLength);
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes(question)));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Request!.Question.Length.Should().Be(MultimodalRequestParser.MaxQuestionLength);
    }

    [Fact]
    public async Task ParseAsync_with_question_exceeding_max_length_returns_400_too_long()
    {
        var question = new string('a', MultimodalRequestParser.MaxQuestionLength + 1);
        var body = BuildMultipart(Boundary,
            (QuestionFieldName, null, null, Encoding.UTF8.GetBytes(question)));
        var (req, ctx) = BuildMultipartRequest(body);

        var result = await CreateParser().ParseAsync(req, ctx, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureStatus.Should().Be(HttpStatusCode.BadRequest);
        result.FailureCode.Should().Be(AiSafetyErrorCodes.AskQuestionTooLong);
    }
}
