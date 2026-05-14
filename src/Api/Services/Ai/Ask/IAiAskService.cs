using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Transport-agnostic application service backing
/// <c>POST /api/ai/ask</c> (B2 PR-A3.5, AB#654 / AB#661).
/// </summary>
public interface IAiAskService
{
    /// <summary>
    /// Submits the user's question and returns the citation-validated answer.
    /// </summary>
    /// <exception cref="Safety.AiSafetyInvariantViolationException">
    /// Citation validation rejected the model's response (numeric traceability
    /// violation, malformed JSON, schema mismatch, or streaming attempted).
    /// </exception>
    Task<AiAnsweredQuestion> AskAsync(AiAskRequest request, CancellationToken cancellationToken);
}
