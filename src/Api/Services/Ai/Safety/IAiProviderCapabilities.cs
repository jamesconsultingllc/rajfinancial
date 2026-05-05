using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Looks up the structured-output capability for a given (provider, model) pair.
/// Used by the safety middleware to gate tool-calling requests at runtime
/// (B2 AB#649 AC2). Backed by the configuration matrix that
/// <see cref="AiOptionsValidator"/> has already validated as complete at startup,
/// so lookups never return <see cref="AiStructuredOutputMode.Unknown"/>.
/// </summary>
internal interface IAiProviderCapabilities
{
    /// <summary>
    /// Returns the configured <see cref="AiStructuredOutputMode"/> for the given
    /// provider and model. Throws <see cref="InvalidOperationException"/> when no
    /// matching row is configured — this should never happen in production because
    /// the startup validator fails closed; treat any throw here as a bug.
    /// </summary>
    AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model);
}
