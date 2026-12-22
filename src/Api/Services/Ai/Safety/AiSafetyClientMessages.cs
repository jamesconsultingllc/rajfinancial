namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// The fixed client-facing messages of <see cref="AiSafetyInvariantViolationException"/>s that
/// <c>ExceptionMiddleware</c> sends in the 422 body.
/// </summary>
/// <remarks>
/// A <c>BusinessRuleException</c> message reaches the client, so it must name no provider, model,
/// deployment, capability mode, table or validator reason code. Those details go to the
/// structured log entry at the throw site. The error code, not the message, is the contract the
/// client branches on.
/// </remarks>
internal static class AiSafetyClientMessages
{
    /// <summary>For <c>AiSafetyErrorCodes.ProviderLacksStructuredOutput</c>.</summary>
    public const string ProviderLacksStructuredOutput =
        "The configured AI model cannot run tools safely, so the request was refused.";

    /// <summary>For <c>AiSafetyErrorCodes.CitationValidationFailed</c> from citation validation.</summary>
    public const string CitationValidationFailed =
        "The AI response could not be verified against your data, so it was not returned.";
}
