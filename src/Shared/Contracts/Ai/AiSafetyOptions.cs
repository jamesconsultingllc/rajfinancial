namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Tunables for B2 safety invariants (AB#649). Bound from <c>Ai:Safety</c>.
/// </summary>
public sealed class AiSafetyOptions
{
    /// <summary>Configuration sub-section under <see cref="AiOptions"/>.</summary>
    public const string SectionName = "Safety";

    /// <summary>
    /// Hard upper bound on <see cref="CitationRetryBudget"/>. Keeps the
    /// <c>safety.retry_attempt</c> activity tag cardinality provably small
    /// (see <c>AiSafetyTelemetry.TagRetryAttempt</c>).
    /// </summary>
    public const int CitationRetryBudgetMax = 5;

    /// <summary>
    /// How many times the citation-validating chat-client decorator may
    /// re-prompt a provider in
    /// <see cref="AiStructuredOutputMode.JsonModeWithValidationRetry"/> mode
    /// when the response fails citation/schema validation. Bounded to
    /// <c>[0, <see cref="CitationRetryBudgetMax"/>]</c>; once the budget is
    /// exhausted, the final failure escalates to a 422 with
    /// <c>AI_CITATION_VALIDATION_FAILED</c>. Default 1.
    /// </summary>
    public int CitationRetryBudget { get; set; } = 1;

    /// <summary>
    /// TTL for confirmation tokens issued by write-preview tools. Default 5 minutes.
    /// </summary>
    public TimeSpan ConfirmTokenTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Confirmation-token store configuration (AC4/5/6). Bound under
    /// <c>Ai:Safety:Confirm</c>.
    /// </summary>
    public AiConfirmOptions Confirm { get; set; } = new();
}
