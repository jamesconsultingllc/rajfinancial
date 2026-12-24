namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Declares which structured-output mode a (provider, model) pair supports for AI
/// safety invariants (B2 AC2, AB#649). Exactly one mode per row; the safety
/// middleware uses this to decide whether to enforce schema-bound validation,
/// retry under JSON mode, or reject calls that need structured output.
/// </summary>
public enum AiStructuredOutputMode
{
    /// <summary>
    /// Default value — must NOT appear in a configured capability row. The startup
    /// validator rejects this so a missing/typoed mode fails loudly.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The provider+model accepts a JSON Schema response format and the runtime
    /// guarantees the response conforms to it. Citation validation can rely on the
    /// schema; no retry budget is needed beyond schema-validation failure (rare).
    /// </summary>
    SchemaBoundStructuredOutput,

    /// <summary>
    /// The provider+model supports JSON mode but NOT schema-bound output. The safety
    /// middleware validates after the call and may retry up to
    /// <see cref="AiSafetyOptions.CitationRetryBudget"/> times before rejecting.
    /// </summary>
    JsonModeWithValidationRetry,

    /// <summary>
    /// The provider+model cannot guarantee any structured output suitable for citation
    /// validation. Tool-calling requests are rejected at the chat client surface with
    /// <c>AI_PROVIDER_LACKS_STRUCTURED_OUTPUT</c>.
    /// </summary>
    UnavailableForToolCalling,
}
