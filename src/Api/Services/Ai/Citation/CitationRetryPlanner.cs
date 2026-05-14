using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Ai.Citation;

/// <summary>
/// Pure helpers that build the retry message list, corrective prompt, and
/// retry <see cref="ChatOptions"/> for <see cref="CitationValidatingChatClient"/>.
/// Extracted from the decorator to keep its type fan-out under the Sonar S1200
/// ceiling and to make the retry contract trivially testable in isolation.
/// </summary>
internal static class CitationRetryPlanner
{
    /// <summary>
    /// Builds the retry message list by inserting a corrective system message
    /// AFTER any existing leading system messages but BEFORE the first
    /// user/assistant turn. Many provider adapters only honor the leading
    /// system block; an end-appended system message is silently demoted.
    /// </summary>
    public static IList<ChatMessage> BuildRetryMessages(
        IList<ChatMessage> originalMessages,
        ValidationFailure failure)
    {
        var retry = new List<ChatMessage>(originalMessages.Count + 1);
        var insertIndex = 0;
        var stillInLeadingSystemBlock = true;
        foreach (var msg in originalMessages)
        {
            retry.Add(msg);
            if (stillInLeadingSystemBlock)
            {
                if (msg.Role == ChatRole.System)
                {
                    insertIndex = retry.Count;
                }
                else
                {
                    // First non-System role ends the leading-system block. Any
                    // System messages later in the conversation must NOT shift
                    // the insertion point — the corrective prompt belongs at
                    // the boundary between the leading system block and the
                    // first user/assistant turn.
                    stillInLeadingSystemBlock = false;
                }
            }
        }

        retry.Insert(insertIndex, new ChatMessage(ChatRole.System, BuildCorrectivePrompt(failure)));
        return retry;
    }

    /// <summary>
    /// Builds the corrective system prompt. References only enum-shaped
    /// <see cref="ValidationFailure"/> fields (PII guard) — never raw
    /// response text or token values.
    /// </summary>
    public static string BuildCorrectivePrompt(ValidationFailure failure) => failure.Kind switch
    {
        FailureKind.MalformedJson =>
            "Your previous response was not valid JSON. Respond with EXACTLY one JSON object matching the requested schema and NOTHING ELSE — no prose, no markdown fences, no commentary.",
        FailureKind.SchemaMismatch =>
            "Your previous response was missing one or more required fields (answer, question, or citations). Respond with EXACTLY one JSON object matching the requested schema with all required fields populated and NOTHING ELSE.",
        FailureKind.UncitedNumeric =>
            "Your previous response included numerics in the answer that were not present in citations. Every number you mention in the answer MUST appear as the `value` of a citation entry. If you cannot cite a number, do not include it.",
        _ =>
            "Your previous response failed safety validation. Respond with EXACTLY one JSON object matching the requested schema and NOTHING ELSE.",
    };

    /// <summary>
    /// Clones the original <see cref="ChatOptions"/> for the retry attempt,
    /// preserving provider-specific settings while forcing tools off.
    /// </summary>
    /// <remarks>
    /// Copilot review (PR #116, round 4, thread PRRT_kwDOF9HAas6AyKnB):
    /// <see cref="ChatOptions.AdditionalProperties"/> and
    /// <see cref="ChatOptions.StopSequences"/> are mutable reference types;
    /// blindly copying the references would let the retry attempt's options
    /// mutate the caller's original (or vice versa) if any downstream
    /// component edits them in place. We deep-copy both into fresh
    /// instances so the retry options are isolated from the caller's
    /// state and from each other across iterations.
    /// </remarks>
    public static ChatOptions BuildRetryOptions(ChatOptions? original)
    {
        if (original is null)
        {
            return new ChatOptions { ToolMode = ChatToolMode.None };
        }

        return new ChatOptions
        {
            ModelId = original.ModelId,
            Temperature = original.Temperature,
            MaxOutputTokens = original.MaxOutputTokens,
            TopP = original.TopP,
            TopK = original.TopK,
            FrequencyPenalty = original.FrequencyPenalty,
            PresencePenalty = original.PresencePenalty,
            Seed = original.Seed,
            ResponseFormat = original.ResponseFormat,
            StopSequences = original.StopSequences is null
                ? null
                : new List<string>(original.StopSequences),
            ConversationId = original.ConversationId,
            AdditionalProperties = original.AdditionalProperties is null
                ? null
                : new AdditionalPropertiesDictionary(original.AdditionalProperties),
            // Tools intentionally omitted — strict re-prompt is JSON-only.
            ToolMode = ChatToolMode.None,
        };
    }
}
