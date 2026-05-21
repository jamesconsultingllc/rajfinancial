namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Single source of truth for limits shared by the JSON Ask endpoint
/// (<c>AiAskRequestValidator</c>, FluentValidation) and the multipart Ask endpoint
/// (<c>MultimodalRequestParser</c>, manual enforcement). Keeping the value here —
/// rather than duplicated as a literal in each enforcement site — guarantees the
/// two endpoints can never drift out of sync. (AB#688)
/// </summary>
internal static class AiAskLimits
{
    /// <summary>
    /// Maximum allowed question length, in characters. Enforced by both endpoints.
    /// </summary>
    public const int MaxQuestionLength = 2000;
}
