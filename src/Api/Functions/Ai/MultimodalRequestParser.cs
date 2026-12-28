using System.Buffers;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Functions.Ai;

/// <summary>
/// Outcome of <see cref="MultimodalRequestParser.ParseAsync"/>. Either a fully validated
/// <see cref="AiMultimodalAskRequest"/> or a typed failure carrying the precise
/// <see cref="HttpStatusCode"/> + <see cref="AiSafetyErrorCodes"/> code the function
/// should surface to the caller. (AB#688)
/// </summary>
internal sealed record MultimodalRequestParseResult
{
    public AiMultimodalAskRequest? Request { get; init; }

    public HttpStatusCode? FailureStatus { get; init; }

    public string? FailureCode { get; init; }

    public string? FailureMessage { get; init; }

    public bool IsSuccess => Request is not null;

    public static MultimodalRequestParseResult Success(AiMultimodalAskRequest request) =>
        new() { Request = request };

    public static MultimodalRequestParseResult Failure(
        HttpStatusCode status,
        string code,
        string message) =>
        new() { FailureStatus = status, FailureCode = code, FailureMessage = message };
}

/// <summary>
/// Parses a <c>multipart/form-data</c> request into a validated
/// <see cref="AiMultimodalAskRequest"/>. Enforces the configured MIME allow-list,
/// per-attachment + total byte limits, and per-request attachment-count limit. (AB#688)
/// </summary>
/// <remarks>
/// <para>
/// Per-section enforcement: per-attachment + total byte limits and the attachment-count
/// limit are checked incrementally as <c>MultipartReader</c> walks each section, so an
/// oversize attachment is rejected without iterating the rest of the body.
/// </para>
/// <para>
/// <b>Buffering note:</b> the upstream <c>ContentNegotiationMiddleware</c> currently
/// drains the entire HTTP body into <c>FunctionContext.Items[RequestBodyBytes]</c>
/// before any function runs. As a result, the per-section bounded reads in this
/// parser are defense-in-depth (preventing buffering past the configured caps in
/// the parser's own working memory), <i>not</i> the first line of memory protection
/// against an oversize request — that is the host's request-size limit + the
/// rate-limit policy. A middleware-level early-reject by <c>Content-Length</c>
/// would close that gap for every endpoint at once and is tracked as a follow-up.
/// </para>
/// <para>
/// Form-part name conventions: <c>question</c> for the text part (required, exactly
/// one; UTF-8 or BOM-marked UTF-16/32), <c>attachment</c> for each binary part
/// (zero or more, ordered). While the gate is off, count and validate the parts
/// but discard their file names and bytes.
/// </para>
/// </remarks>
public sealed class MultimodalRequestParser(IOptions<AiAskMultimodalOptions> options)
{
    internal const string QuestionFieldName = "question";
    internal const string AttachmentFieldName = "attachment";

    private const string PlainTextMediaType = "text/plain";
    private const string FileNameParameter = "filename";
    private const string ExtendedFileNameParameter = "filename*";
    private const int MaxBoundaryLength = 70; // RFC 2046 section 5.1.1
    private const string BoundaryPunctuation = "'()+_,-./:=? ";

    /// <summary>
    /// References <see cref="AiAskLimits.MaxQuestionLength"/> directly so the
    /// JSON and multipart endpoints can never drift out of sync. Multipart bypasses
    /// FluentValidation, so the parser enforces the same character cap inline.
    /// </summary>
    internal const int MaxQuestionLength = AiAskLimits.MaxQuestionLength;

    private readonly AiAskMultimodalOptions _options = options.Value;
    private readonly HashSet<string> _allowedMediaTypes = new(
        (options.Value.AllowedMediaTypes ?? []).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()),
        StringComparer.OrdinalIgnoreCase);

    internal async Task<MultimodalRequestParseResult> ParseAsync(
        HttpRequestData request,
        FunctionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        if (!TryGetBoundary(request, out var boundary))
        {
            return MultimodalRequestParseResult.Failure(
                HttpStatusCode.BadRequest,
                AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                "Request must be 'multipart/form-data' with a valid boundary parameter.");
        }

        if (!TryResolveBodyStream(request, context, out var bodyStream, out var leasedStream, out var immediateFailure))
        {
            return immediateFailure!;
        }

        try
        {
            return await ReadMultipartAsync(bodyStream, boundary, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException)
        {
            // Multipart and decoder errors can include raw headers or bytes.
            return MultimodalRequestParseResult.Failure(
                HttpStatusCode.BadRequest,
                AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                "The multipart body is malformed.");
        }
        catch (IOException) when (leasedStream is not null && !cancellationToken.IsCancellationRequested)
        {
            // A truncated part in an already-buffered request is not a transport failure.
            return MultimodalRequestParseResult.Failure(
                HttpStatusCode.BadRequest,
                AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                "The multipart body is incomplete.");
        }
        finally
        {
            // Only dispose the MemoryStream we created from the captured-bytes
            // path. request.Body is owned by the host pipeline and must not be
            // disposed here.
            if (leasedStream is not null)
                await leasedStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Pick the body stream the parser should read from, preferring the bytes
    /// captured by <c>ContentNegotiationMiddleware</c>
    /// (<see cref="FunctionContextKeys.RequestBodyBytes"/>) and falling back
    /// to <see cref="HttpRequestData.Body"/> when the middleware did not capture
    /// (e.g., tests bypassing the pipeline). Returns <c>false</c> with a populated
    /// <paramref name="failure"/> when the captured bytes are present but empty
    /// (consistent malformed classification). <paramref name="leasedStream"/> is
    /// non-null only when the parser owns the stream and must dispose it;
    /// <c>request.Body</c> belongs to the host.
    /// </summary>
    private static bool TryResolveBodyStream(
        HttpRequestData request,
        FunctionContext context,
        out Stream bodyStream,
        out MemoryStream? leasedStream,
        out MultimodalRequestParseResult? failure)
    {
        if (context.Items.TryGetValue(FunctionContextKeys.RequestBodyBytes, out var raw) && raw is byte[] arr)
        {
            if (arr.Length == 0)
            {
                bodyStream = default!;
                leasedStream = null;
                failure = MultimodalRequestParseResult.Failure(
                    HttpStatusCode.BadRequest,
                    AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                    "Multipart body was empty or could not be read.");
                return false;
            }
            var ms = new MemoryStream(arr, writable: false);
            bodyStream = ms;
            leasedStream = ms;
            failure = null;
            return true;
        }

        var body = request.Body;
        if (body.CanSeek)
        {
            body.Position = 0;
        }
        bodyStream = body;
        leasedStream = null;
        failure = null;
        return true;
    }

    private async Task<MultimodalRequestParseResult> ReadMultipartAsync(
        Stream bodyStream,
        string boundary,
        CancellationToken cancellationToken)
    {
        var reader = new MultipartReader(boundary, bodyStream);
        string? question = null;
        var attachments = new List<AiMultimodalAttachment>();
        long totalBytes = 0;
        var sectionCount = 0;

        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false)) is not null)
        {
            sectionCount++;
            if (!TryReadFormData(section, out var disposition, out var fieldName))
            {
                return MultimodalRequestParseResult.Failure(
                    HttpStatusCode.BadRequest,
                    AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                    "Multipart section was missing a valid form-data Content-Disposition header.");
            }

            var sectionResult = await HandleSectionAsync(
                section,
                disposition!,
                fieldName!,
                _allowedMediaTypes,
                attachments,
                question,
                totalBytes,
                cancellationToken).ConfigureAwait(false);

            if (sectionResult.Failure is { } fail) return fail;
            question = sectionResult.QuestionAfter;
            totalBytes = sectionResult.TotalBytesAfter;
        }

        if (sectionCount == 0)
        {
            // Empty multipart body (request.Body had no parts to read). Mirrors
            // the captured-bytes path's MALFORMED classification so empty bodies
            // are consistently malformed regardless of which path was taken —
            // never AI_ASK_QUESTION_REQUIRED, which would imply the body parsed
            // but the 'question' part was missing.
            return MultimodalRequestParseResult.Failure(
                HttpStatusCode.BadRequest,
                AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                "Multipart body was empty or contained no form-data sections.");
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            return MultimodalRequestParseResult.Failure(
                HttpStatusCode.BadRequest,
                AiSafetyErrorCodes.AskQuestionRequired,
                "The 'question' form part is required and must be non-empty.");
        }

        return MultimodalRequestParseResult.Success(new AiMultimodalAskRequest
        {
            // Pass the question verbatim (no Trim()). The model's system prompt
            // requires it echoed exactly, and AiAskRequestValidator (the JSON
            // sibling endpoint) does not trim either — keeping behavior aligned
            // across the two endpoints.
            Question = question,
            Attachments = attachments,
        });
    }

    private readonly record struct SectionOutcome(
        MultimodalRequestParseResult? Failure,
        string? QuestionAfter,
        long TotalBytesAfter);

    private static SectionOutcome InvalidQuestion(string? question, long totalBytes) =>
        new(MultimodalRequestParseResult.Failure(
            HttpStatusCode.BadRequest,
            AiSafetyErrorCodes.AskMultimodalMalformedRequest,
            "The 'question' part must be a plain text field."), question, totalBytes);

    private static bool TryReadFormData(
        MultipartSection section,
        out ContentDispositionHeaderValue? disposition,
        out string? fieldName)
    {
        disposition = null;
        fieldName = null;

        if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var parsed)
            || parsed is null
            || !parsed.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        disposition = parsed;
        fieldName = HeaderUtilities.RemoveQuotes(parsed.Name).ToString();
        return true;
    }

    private async Task<SectionOutcome> HandleSectionAsync(
        MultipartSection section,
        ContentDispositionHeaderValue disposition,
        string fieldName,
        HashSet<string> allowedTypes,
        List<AiMultimodalAttachment> attachments,
        string? question,
        long totalBytes,
        CancellationToken cancellationToken)
    {
        if (string.Equals(fieldName, QuestionFieldName, StringComparison.OrdinalIgnoreCase))
        {
            // A file submitted under "question" must not become provider-bound text.
            if (!IsTextQuestion(section, disposition))
            {
                return InvalidQuestion(question, totalBytes);
            }

            if (question is not null)
            {
                return new SectionOutcome(
                    MultimodalRequestParseResult.Failure(
                        HttpStatusCode.BadRequest,
                        AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                        "Multiple 'question' parts are not allowed."),
                    question,
                    totalBytes);
            }

            var text = await MultimodalQuestionReader.ReadAsync(section.Body, cancellationToken).ConfigureAwait(false);
            if (text is null || text.Length > MaxQuestionLength)
            {
                return new SectionOutcome(
                    MultimodalRequestParseResult.Failure(
                        HttpStatusCode.BadRequest,
                        AiSafetyErrorCodes.AskQuestionTooLong,
                        $"Question must be {MaxQuestionLength} characters or fewer."),
                    question,
                    totalBytes);
            }
            if (text.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)))
            {
                return InvalidQuestion(question, totalBytes);
            }
            return new SectionOutcome(null, text, totalBytes);
        }

        if (!string.Equals(fieldName, AttachmentFieldName, StringComparison.OrdinalIgnoreCase))
        {
            // Unknown form parts are rejected as malformed. Silently skipping them
            // (a) risks the MultipartReader stalling because we never drain
            // section.Body, (b) lets clients bypass the per-request size budget
            // by stuffing large unknown fields, and (c) hides client bugs.
            return new SectionOutcome(
                MultimodalRequestParseResult.Failure(
                    HttpStatusCode.BadRequest,
                    AiSafetyErrorCodes.AskMultimodalMalformedRequest,
                    "Unexpected form-data field. Only 'question' and 'attachment' are allowed."),
                question,
                totalBytes);
        }

        return await HandleAttachmentSectionAsync(
            section, disposition, allowedTypes, attachments, question, totalBytes, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsTextQuestion(MultipartSection section, ContentDispositionHeaderValue disposition) =>
        !disposition.Parameters.Any(p =>
            p.Name.Equals(FileNameParameter, StringComparison.OrdinalIgnoreCase) ||
            p.Name.Equals(ExtendedFileNameParameter, StringComparison.OrdinalIgnoreCase)) &&
        (section.ContentType is null || NormalizeMediaType(section.ContentType) == PlainTextMediaType);

    private async Task<SectionOutcome> HandleAttachmentSectionAsync(
        MultipartSection section,
        ContentDispositionHeaderValue disposition,
        HashSet<string> allowedTypes,
        List<AiMultimodalAttachment> attachments,
        string? question,
        long totalBytes,
        CancellationToken cancellationToken)
    {
        if (attachments.Count >= _options.MaxAttachmentCount)
        {
            return new SectionOutcome(
                MultimodalRequestParseResult.Failure(
                    HttpStatusCode.RequestEntityTooLarge,
                    AiSafetyErrorCodes.AskAttachmentLimitExceeded,
                    $"At most {_options.MaxAttachmentCount} attachments are allowed per request."),
                question, totalBytes);
        }

        var mediaType = NormalizeMediaType(section.ContentType);
        if (mediaType is null || !allowedTypes.Contains(mediaType))
        {
            return new SectionOutcome(
                MultimodalRequestParseResult.Failure(
                    HttpStatusCode.UnsupportedMediaType,
                    AiSafetyErrorCodes.AskAttachmentUnsupportedMediaType,
                    "Attachment media type is not in the allow-list."),
                question, totalBytes);
        }

        var capture = await MultimodalAttachmentReader.ReadBoundedAsync(
            section.Body, _options, totalBytes, cancellationToken).ConfigureAwait(false);
        if (capture.Failure is not null)
            return new SectionOutcome(capture.Failure, question, totalBytes);

        var fn = _options.AttachmentsEnabled ? HeaderUtilities.RemoveQuotes(disposition.FileName).ToString() : null;
        attachments.Add(new AiMultimodalAttachment(
            FileName: string.IsNullOrEmpty(fn) ? null : fn,
            MediaType: mediaType,
            Bytes: capture.Bytes));
        return new SectionOutcome(null, question, totalBytes + capture.Length);
    }

    private static bool TryGetBoundary(HttpRequestData request, out string boundary)
    {
        boundary = string.Empty;
        if (!request.Headers.TryGetValues("Content-Type", out var values))
        {
            return false;
        }

        foreach (var value in values)
        {
            if (!MediaTypeHeaderValue.TryParse(value, out var mediaType) || mediaType is null)
            {
                continue;
            }

            if (!mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var raw = HeaderUtilities.RemoveQuotes(mediaType.Boundary).ToString();
            if (IsValidBoundary(raw))
            {
                boundary = raw;
                return true;
            }
        }

        return false;
    }

    private static bool IsValidBoundary(string value) =>
        value.Length is > 0 and <= MaxBoundaryLength &&
        value[^1] != ' ' &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || BoundaryPunctuation.Contains(c));

    private static string? NormalizeMediaType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        if (!MediaTypeHeaderValue.TryParse(raw, out var parsed) || parsed is null)
        {
            return null;
        }
        var mt = parsed.MediaType.ToString();
        return string.IsNullOrEmpty(mt) ? null : mt.ToLowerInvariant();
    }
}

/// <summary>Preserve StreamReader's BOM support without silently replacing invalid bytes.</summary>
internal static class MultimodalQuestionReader
{
    // UTF-32 is the widest supported encoding; allow one extra code point for the BOM.
    private const int MaxBytes = (MultimodalRequestParser.MaxQuestionLength + 1) * sizeof(uint);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
    private static readonly Encoding[] Encodings =
    [
        // Check UTF-32 first: the little-endian BOM starts with the UTF-16LE BOM.
        new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
        Utf8,
    ];

    /// <returns>The decoded field, or null if the encoded size exceeds the question limit.</returns>
    internal static async Task<string?> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxBytes + 1];
        var count = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (count > MaxBytes) return null;

        var bytes = buffer.AsSpan(0, count);
        foreach (var encoding in Encodings)
        {
            if (bytes.StartsWith(encoding.Preamble))
                return encoding.GetString(bytes[encoding.Preamble.Length..]);
        }
        return Utf8.GetString(bytes);
    }
}

/// <summary>Enforces both byte limits without retaining disabled attachment payloads.</summary>
internal static class MultimodalAttachmentReader
{
    private const int CopyBufferSize = 81920;

    internal readonly record struct CaptureResult(
        MultimodalRequestParseResult? Failure, long Length = 0, ReadOnlyMemory<byte> Bytes = default);

    internal static async Task<CaptureResult> ReadBoundedAsync(
        Stream source,
        AiAskMultimodalOptions options,
        long totalBytes,
        CancellationToken cancellationToken)
    {
        var hardCap = Math.Min(options.MaxAttachmentBytes, Math.Max(options.MaxTotalBytes - totalBytes, 0L));
        // Read up to hardCap+1 bytes — the +1 lets us detect overflow without loading
        // the entire over-budget payload into memory. Each ReadAsync call is clamped
        // to the remaining budget (plus the +1 sentinel) so we cannot overshoot the
        // cap by more than one byte, regardless of CopyBufferSize.
        // Initial MemoryStream capacity = min(hardCap, CopyBufferSize). Pre-sizing to
        // the full hardCap would allocate ~10 MiB per attachment under the default
        // cap regardless of actual payload size (and would attempt an int.MaxValue
        // allocation if misconfigured to a very large limit); doubling from the
        // copy-buffer size is the right tradeoff — small payloads stay small, large
        // payloads still avoid the default 256-byte ctor's growth churn. Rent the
        // copy buffer from the shared pool — returned in finally so abnormal exits
        // don't leak capacity.
        var initialCapacity = (int)Math.Min(hardCap, CopyBufferSize);
        using var buffer = options.AttachmentsEnabled ? new MemoryStream(initialCapacity) : null;
        var rented = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            long copied = 0;
            while (true)
            {
                // Remaining = (hardCap - copied) bytes still in-budget, plus 1 sentinel
                // byte we are willing to read past the cap to detect overflow.
                var remaining = hardCap - copied + 1;
                if (remaining <= 0) break;
                var toRead = (int)Math.Min(CopyBufferSize, remaining);
                var read = await source.ReadAsync(rented.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;

                copied += read;
                if (copied > options.MaxAttachmentBytes)
                {
                    return new CaptureResult(MultimodalRequestParseResult.Failure(
                        HttpStatusCode.RequestEntityTooLarge,
                        AiSafetyErrorCodes.AskAttachmentTooLarge,
                        $"A single attachment exceeded the limit of {options.MaxAttachmentBytes} bytes."));
                }
                if (copied > hardCap)
                {
                    return new CaptureResult(MultimodalRequestParseResult.Failure(
                        HttpStatusCode.RequestEntityTooLarge,
                        AiSafetyErrorCodes.AskTotalPayloadTooLarge,
                        $"Total attachment payload exceeded {options.MaxTotalBytes} bytes."));
                }

                if (buffer is not null)
                    await buffer.WriteAsync(rented.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (buffer is null) return new CaptureResult(null, copied);

            // Avoid both pitfalls: (a) ToArray() always copies — wasteful when the
            // backing buffer is already tightly sized, (b) GetBuffer() can retain
            // up to ~2x the payload size after MemoryStream's last doubling step
            // — wasteful when the slack is large. Choose per call: if slack is
            // ≤25%, return a slice over GetBuffer(); otherwise compact via ToArray
            // so the over-allocated tail is released to the GC. MemoryStream.Dispose
            // does not free the array, so the slice remains valid past 'using'.
            var underlying = buffer.GetBuffer();
            var length = (int)buffer.Length;
            ReadOnlyMemory<byte> bytes = underlying.Length <= length + (length / 4)
                ? new ReadOnlyMemory<byte>(underlying, 0, length)
                : buffer.ToArray();
            return new CaptureResult(null, copied, bytes);
        }
        finally
        {
            // clearArray: true zeroes the rented buffer before returning it to
            // the pool. Attachment bytes are user-supplied and may contain PII
            // (financial documents, identity images, etc.); pooled buffers are
            // reused process-wide, and without clearing the next tenant of the
            // same buffer slot would observe leftover plaintext until they
            // overwrite it. Cost is one memset per attachment, negligible vs.
            // the I/O.
            ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }
}
