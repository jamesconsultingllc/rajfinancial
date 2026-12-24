namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// The fixed client-facing messages of <see cref="AiSafetyInvariantViolationException"/>s that
/// <c>ExceptionMiddleware</c> sends in the 422 body.
/// </summary>
/// <remarks>
/// A <c>BusinessRuleException</c> message reaches the client, so it must name no provider, model,
/// deployment, capability mode, tool, table or validator reason code. Those details go to the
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

    /// <summary>For <c>AiSafetyErrorCodes.WriteRequiresPreview</c>, every rejection path alike.</summary>
    public const string WriteRequiresPreview =
        "This change needs a new preview before it can be confirmed.";

    /// <summary>For <c>AiSafetyErrorCodes.ConfirmTokenExpired</c>.</summary>
    public const string ConfirmTokenExpired =
        "This confirmation has expired. Request a new preview.";

    /// <summary>For <c>AiSafetyErrorCodes.ConfirmInFlight</c>.</summary>
    public const string ConfirmInFlight =
        "This change is already being applied. Try again shortly.";

    /// <summary>For <c>AiSafetyErrorCodes.ConfirmExecutionIncomplete</c>.</summary>
    public const string ConfirmExecutionIncomplete =
        "An earlier attempt to apply this change did not finish, so its outcome is unknown. " +
        "Request a new preview rather than retrying.";

    /// <summary>For <c>AiSafetyErrorCodes.EntityScopeViolation</c>.</summary>
    public const string EntityScopeViolation =
        "You do not have access to the data this action needs.";

    /// <summary>
    /// For <c>AiSafetyErrorCodes.EntityScopeViolation</c> when a claimed token of a caller-owned
    /// action no longer matches the verified caller.
    /// </summary>
    public const string CallerOwnedTokenMismatch =
        "This confirmation token could not be matched to the verified caller.";
}
