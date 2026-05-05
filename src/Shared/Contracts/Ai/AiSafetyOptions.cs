namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Tunables for B2 safety invariants (AB#649). Bound from <c>Ai:Safety</c>.
/// </summary>
public sealed class AiSafetyOptions
{
    /// <summary>Configuration sub-section under <see cref="AiOptions"/>.</summary>
    public const string SectionName = "Safety";

    /// <summary>
    /// How many times the safety middleware may re-prompt a provider in
    /// <see cref="AiStructuredOutputMode.JsonModeWithValidationRetry"/> mode when the
    /// response fails citation/schema validation. Bounded; further failures escalate
    /// to a 422 with <c>AI_CITATION_VALIDATION_FAILED</c>. Default 1.
    /// </summary>
    public int CitationRetryBudget { get; set; } = 1;

    /// <summary>
    /// TTL for confirmation tokens issued by write-preview tools. Default 5 minutes.
    /// </summary>
    public TimeSpan ConfirmTokenTtl { get; set; } = TimeSpan.FromMinutes(5);
}
