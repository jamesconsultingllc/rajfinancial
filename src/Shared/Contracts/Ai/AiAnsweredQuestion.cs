namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Structured AI response shape produced by the
/// <c>AskFunction</c>/<c>AiAskService</c> path (PR-A3.5). This is the canonical
/// "answered question" envelope every AI provider must return text in: a
/// natural-language <see cref="Answer"/> body and a typed
/// <see cref="Citations"/> block carrying every numeric value referenced by the
/// answer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why structured (B2 AC1, AB#649).</b> Free-text numeric content
/// ("$42,300", "12.5%", "3 children") cannot be hyperlinked to source data.
/// Forcing every numeric reference into <see cref="Citations"/> means the UI
/// can render every number as a verifiable link to the source row, the audit
/// log can prove provenance, and the citation validator
/// (<c>AiCitationValidator</c>) can fail-closed when a provider hallucinates
/// a number that has no entry here.
/// </para>
/// <para>
/// <b>Wire format.</b> Serialized as System.Text.Json over the chat-protocol
/// boundary (provider responses) and as JSON over the HTTP API to the React
/// client. NOT MemoryPack-serialized: provider responses are JSON regardless,
/// and consistency with the JSON wire format dominates over the marginal
/// MemoryPack speedup on a path that already pays the LLM round-trip cost.
/// </para>
/// </remarks>
public sealed record AiAnsweredQuestion
{
    /// <summary>
    /// The natural-language answer text. Numeric content here MUST be present in
    /// <see cref="Citations"/> (enforced by <c>AiCitationValidator</c>).
    /// </summary>
    public required string Answer { get; init; }

    /// <summary>
    /// The original user question, echoed back so client-side conversation
    /// state can pair the answer with the question that produced it without
    /// having to round-trip the prompt separately.
    /// </summary>
    public required string Question { get; init; }

    /// <summary>
    /// Every numeric value referenced by <see cref="Answer"/>, with its source.
    /// MAY be empty if the answer is purely qualitative — the validator only
    /// fires when free-text numbers exist outside this list.
    /// </summary>
    public IReadOnlyList<AiCitation> Citations { get; init; } = [];
}

/// <summary>
/// One numeric data point cited by an <see cref="AiAnsweredQuestion.Answer"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Decimal value.</b> The value field uses <see cref="decimal"/>, NOT
/// <see cref="double"/>, because the AI answer set is finance-grade — currency,
/// rates, tax brackets — where <see cref="double"/> rounding noise is unacceptable.
/// AI DTOs serialize as JSON only (no MemoryPack), so the entity-vs-DTO type-mapping
/// rule that swaps decimal → double for MemoryPack compatibility does NOT apply here.
/// </para>
/// </remarks>
public sealed record AiCitation
{
    /// <summary>Stable identifier for the source row (e.g., entity id, snapshot id).</summary>
    public required string SourceId { get; init; }

    /// <summary>Human-readable label for the source ("Account: 401k Vanguard 2026Q1").</summary>
    public required string SourceLabel { get; init; }

    /// <summary>The numeric value referenced from <see cref="AiAnsweredQuestion.Answer"/>.</summary>
    public required decimal Value { get; init; }

    /// <summary>
    /// ISO-4217 currency code if <see cref="Value"/> is monetary, else <see langword="null"/>
    /// (e.g., for percentages, counts).
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Optional unit annotation for non-monetary values: "%", "count", "years".
    /// Mutually exclusive with <see cref="CurrencyCode"/> in well-formed responses;
    /// the validator does not enforce mutual exclusion (forward-compat for hybrid
    /// units), but UI rendering should treat <see cref="CurrencyCode"/> as winning.
    /// </summary>
    public string? Unit { get; init; }
}
