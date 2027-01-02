namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// The startup half of the AB#674 token-exchange refusal: reads <see cref="TableStorageTokenExchangeGuard"/> once,
/// when the validator that owns this instance is created, and returns that result to every validation by that
/// validator, including configuration reloads. The options system creates the validators when the host first
/// resolves those options, no later than startup validation.
/// </summary>
/// <remarks>
/// Each validator holds its own instance, so the variable is read once per host for each options type, whatever the
/// configured mode; nothing is shared between hosts or held in a static. A variable that appears after startup
/// therefore fails neither a reload nor a later first resolution of the options; <see cref="TableStorageCredential"/>
/// refuses it on every token request instead, and startup validation rejects it at the host's next start.
/// </remarks>
internal sealed class TableStorageTokenExchangeStartupCheck
{
    /// <summary>
    /// Whether <see cref="TableStorageTokenExchangeGuard.FederatedTokenFileVariable"/> was set when this instance
    /// was created.
    /// </summary>
    public bool WasTokenExchangeConfigured { get; } = TableStorageTokenExchangeGuard.IsTokenExchangeConfigured();
}
