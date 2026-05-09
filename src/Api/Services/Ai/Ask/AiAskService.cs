using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Default <see cref="IAiAskService"/>. Resolves the citation-validating
/// pipeline via <see cref="IChatClientFactory"/>, prompts for raw JSON
/// matching <see cref="AiAnsweredQuestion"/>, and parses the validated
/// response back into the DTO.
/// </summary>
/// <remarks>
/// <para><b>System prompt contract.</b> The citation decorator strips a
/// trailing <c>```json</c> fence but rejects any leading preamble. The
/// system prompt instructs the model to emit raw JSON only.</para>
/// <para><b>No bypass.</b> This service MUST NOT set
/// <see cref="AiSafetyErrorCodes.BypassCitationValidationKey"/>.</para>
/// </remarks>
internal sealed partial class AiAskService(
    IChatClientFactory chatClientFactory,
    ILogger<AiAskService> logger) : IAiAskService
{
    private static readonly Regex CodeFenceRegex = new(
        @"^\s*```(?:json)?\s*\r?\n?([\s\S]*?)\r?\n?```\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions DeserializeOptions = new(JsonSerializerDefaults.Web);

    private const string SystemPrompt = """
        You are a financial-planning assistant for RAJ Financial.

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
        - Use digit form for all numerics, e.g. `12000`, not `twelve thousand`. Use K/M/B/T suffixes only when the cited source value is already scaled the same way.
        - If you have no data to cite, return `"citations": []` and keep the answer purely qualitative (no numbers).
        - Use ISO 4217 codes for `currencyCode` when the value is monetary (e.g., "USD"); otherwise omit or set null.
        """;

    public async Task<AiAnsweredQuestion> AskAsync(AiAskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var client = chatClientFactory.GetClient();

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, request.Question),
        };

        var options = new ChatOptions();

        var response = await client.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

        var text = response.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            LogEmptyResponseAfterValidation();
            throw new AiSafetyInvariantViolationException(
                AiSafetyErrorCodes.CitationValidationFailed,
                "AI provider returned an empty response after citation validation.");
        }

        return Deserialize(text);
    }

    private AiAnsweredQuestion Deserialize(string text)
    {
        var match = CodeFenceRegex.Match(text);
        var payload = match.Success ? match.Groups[1].Value : text;

        try
        {
            var parsed = JsonSerializer.Deserialize<AiAnsweredQuestion>(payload, DeserializeOptions);
            if (parsed is null)
            {
                LogPostValidationDeserializeFailed("null_payload");
                throw new AiSafetyInvariantViolationException(
                    AiSafetyErrorCodes.CitationValidationFailed,
                    "AI response deserialized to null after citation validation.");
            }
            return parsed;
        }
        catch (JsonException ex)
        {
            // Defensive: citation decorator already rejects malformed JSON.
            // Log exception type only (no message / payload — PII guard).
            LogPostValidationDeserializeFailed(ex.GetType().FullName ?? "JsonException");
            throw new AiSafetyInvariantViolationException(
                AiSafetyErrorCodes.CitationValidationFailed,
                "Failed to deserialize AI response after citation validation.");
        }
    }

    [LoggerMessage(EventId = 8201, Level = LogLevel.Warning,
        Message = "AI ask: provider returned empty text after citation validation passed.")]
    private partial void LogEmptyResponseAfterValidation();

    [LoggerMessage(EventId = 8202, Level = LogLevel.Warning,
        Message = "AI ask: post-validation deserialization failed (errorType={ErrorType}).")]
    private partial void LogPostValidationDeserializeFailed(string errorType);
}
