using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Default <see cref="IAiMultimodalAskService"/>. Mirrors <see cref="AiAskService"/>'s
/// system-prompt + citation-validating pipeline contract, but builds a
/// multipart <see cref="ChatMessage"/> (text + image/PDF parts) and routes through the
/// capability profile chosen by <see cref="AttachmentVisionRoutingPredicate"/>. (AB#688)
/// </summary>
/// <remarks>
/// <para><b>No bypass.</b> This service MUST NOT set
/// <see cref="AiSafetyErrorCodes.BypassCitationValidationKey"/>.</para>
/// <para><b>Attachment gate (AB#1137).</b> This is the only code that sends attachments to
/// the provider, so <see cref="AiAskAttachmentGate"/> runs here, before routing,
/// <c>GetClient</c> and <see cref="DataContent"/> building.</para>
/// </remarks>
internal sealed partial class AiMultimodalAskService(
    IChatClientFactory chatClientFactory,
    AttachmentVisionRoutingPredicate routingPredicate,
    AiAskAttachmentGate attachmentGate,
    ILogger<AiMultimodalAskService> logger) : IAiMultimodalAskService
{
    private static readonly Regex CodeFenceRegex = new(
        @"^\s*```(?:json)?\s*\r?\n?([\s\S]*?)\r?\n?```\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions DeserializeOptions = new(JsonSerializerDefaults.Web);

    private const string SystemPrompt = """
        You are a financial-planning assistant for RAJ Financial. The user may attach
        images (screenshots, charts, photos of statements) and PDF documents. Read the
        attachments and use them as primary evidence for any numeric assertions in the
        answer.

        Respond with EXACTLY one JSON object matching this schema and NOTHING ELSE:
        {
          "answer": "<natural-language answer text>",
          "question": "<the user's question, echoed verbatim>",
          "citations": [
            { "sourceId": "<id>", "sourceLabel": "<human label>", "value": <number>, "currencyCode": "<ISO 4217 or null>", "unit": "<unit or null>" }
          ]
        }

        Rules:
        - Return ONLY the JSON object. No prose before or after. No markdown fences. No commentary.
        - Every numeric value mentioned in the answer text MUST appear as a citation entry's `value`.
        - When citing a number that appears in an attachment, set `sourceLabel` to a short description of where it was read from (e.g., "Attached statement, line 4").
        - Use digit form for all numerics, e.g. `12000`, not `twelve thousand`. Use K/M/B/T suffixes only when the cited source value is already scaled the same way.
        - If you have no data to cite, return `"citations": []` and keep the answer purely qualitative (no numbers).
        - Use ISO 4217 codes for `currencyCode` when the value is monetary (e.g., "USD"); otherwise omit or set null.
        """;

    public Task<AiAnsweredQuestion> AskAsync(
        AiMultimodalAskRequest request,
        CancellationToken cancellationToken) =>
        AskAsync(request, _ => Task.CompletedTask, cancellationToken);

    public async Task<AiAnsweredQuestion> AskAsync(
        AiMultimodalAskRequest request,
        Func<AiAnsweredQuestion, Task> processAnswer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(processAnswer);

        // IReadOnlyList can wrap a mutable list. Only send the parts checked by the gate.
        AiMultimodalAttachment[] attachments = [.. request.Attachments];
        attachmentGate.EnsureAllowed(attachments.Length);
        var activity = AiAskMultimodalTelemetry.StartActivity(attachments.Length);

        var telemetry = new AiAskMultimodalTelemetry(logger);
        AiAnsweredQuestion answer;
        try
        {
            activity?.SetTag(AiAskMultimodalTelemetry.TagAttachmentKinds, ClassifyKinds(attachments));
            var profile = routingPredicate.Decide(attachments);
            activity?.SetTag(AiAskMultimodalTelemetry.TagCapabilityProfile, profile.ToString());

            telemetry.Stage = AiAskMultimodalTelemetry.ClientResolution;
            var client = chatClientFactory.GetClient(profile);

            telemetry.Stage = AiAskMultimodalTelemetry.RequestPreparation;
            var userContents = new List<AIContent>(capacity: 1 + attachments.Length)
            {
                new TextContent(request.Question),
            };
            foreach (var attachment in attachments)
            {
                userContents.Add(new DataContent(attachment.Bytes, attachment.MediaType));
            }

            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, SystemPrompt),
                new(ChatRole.User, userContents),
            };

            telemetry.Stage = AiAskMultimodalTelemetry.ChatPipeline;
            var response = await client.GetResponseAsync(messages, new ChatOptions(), cancellationToken)
                .ConfigureAwait(false);

            telemetry.Stage = AiAskMultimodalTelemetry.ResponseProcessing;
            answer = Deserialize(response.Text);

            telemetry.Stage = AiAskMultimodalTelemetry.AnswerResponse;
            await processAnswer(answer).ConfigureAwait(false);
            AiAskMultimodalTelemetry.CompleteActivity(activity);
            return answer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            AiAskMultimodalTelemetry.Observe(() => telemetry.RecordFailure(activity, ex, cancellationToken));
            throw;
        }
        finally
        {
            AiAskMultimodalTelemetry.StopActivity(activity);
        }
    }

    internal static string ClassifyKinds(IReadOnlyCollection<AiMultimodalAttachment> attachments)
    {
        var hasImage = false;
        var hasPdf = false;
#pragma warning disable S3267 // Multi-flag accumulation (hasImage + hasPdf) over a single pass doesn't compose into a single .Where/.Select.
        foreach (var a in attachments)
        {
            if (a.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) hasImage = true;
            else if (a.MediaType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase)) hasPdf = true;
        }
#pragma warning restore S3267
        return (hasImage, hasPdf) switch
        {
            (true, true) => "image+pdf",
            (true, false) => AiAskMultimodalTelemetry.ImageKind,
            (false, true) => "pdf",
            _ => "none",
        };
    }

    // Like parser event 8222: a failed sink write is only counted, so the citation failure still decides the
    // outcome; any other logger failure propagates.
    private AiAnsweredQuestion Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            AiAskMultimodalTelemetry.Observe(LogEmptyResponseAfterValidation, sinkWriteFailuresOnly: true);
            throw new AiSafetyInvariantViolationException(
                AiSafetyErrorCodes.CitationValidationFailed,
                "AI provider returned an empty response after citation validation.");
        }

        var match = CodeFenceRegex.Match(text);
        var payload = match.Success ? match.Groups[1].Value : text;

        try
        {
            var parsed = JsonSerializer.Deserialize<AiAnsweredQuestion>(payload, DeserializeOptions);
            if (parsed is null)
            {
                AiAskMultimodalTelemetry.Observe(() => LogPostValidationDeserializeFailed("null_payload"),
                    sinkWriteFailuresOnly: true);
                throw new AiSafetyInvariantViolationException(
                    AiSafetyErrorCodes.CitationValidationFailed,
                    "AI response deserialized to null after citation validation.");
            }
            return parsed;
        }
        catch (JsonException ex)
        {
            var errorType = ex.GetType().FullName ?? "JsonException";
            AiAskMultimodalTelemetry.Observe(() => LogPostValidationDeserializeFailed(errorType),
                sinkWriteFailuresOnly: true);
            throw new AiSafetyInvariantViolationException(
                AiSafetyErrorCodes.CitationValidationFailed,
                "Failed to deserialize AI response after citation validation.");
        }
    }

    [LoggerMessage(EventId = 8240, Level = LogLevel.Warning,
        Message = "AI multimodal ask: provider returned empty text after citation validation passed.")]
    private partial void LogEmptyResponseAfterValidation();

    [LoggerMessage(EventId = 8241, Level = LogLevel.Warning,
        Message = "AI multimodal ask: post-validation deserialization failed (errorType={ErrorType}).")]
    private partial void LogPostValidationDeserializeFailed(string errorType);
}
