namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Request body for <c>POST /api/ai/ask</c> (PR-A3.5, AB#654).
/// </summary>
/// <remarks>
/// JSON-only DTO. The corresponding response is <see cref="AiAnsweredQuestion"/>;
/// numeric content in the answer is enforced into the typed
/// <see cref="AiAnsweredQuestion.Citations"/> block by the citation-validating
/// chat-client decorator.
/// </remarks>
public sealed record AiAskRequest
{
    /// <summary>
    /// The user's natural-language question. Validated 1..2000 chars by
    /// <c>AiAskRequestValidator</c>; the validator emits the AI-specific
    /// error codes <c>AI_ASK_QUESTION_REQUIRED</c> / <c>AI_ASK_QUESTION_TOO_LONG</c>.
    /// </summary>
    public required string Question { get; init; }
}
