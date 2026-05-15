namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Identifies a built-in AI provider.
/// </summary>
/// <remarks>
/// <para>
/// The enum is the authoritative dispatch key for <c>IChatClientFactory</c> implementations.
/// Today it supports two providers: <see cref="Anthropic"/> (cloud, API-key authenticated;
/// default in non-Development environments) and <see cref="Ollama"/> (local daemon, keyless;
/// default in Development). Bringing a new provider online is a four-step change: add the
/// enum value, add a provider package, register an <c>IChatClientProvider</c> via DI, and
/// add a capability row to <c>Ai:ProviderCapabilities</c>.
/// </para>
/// <para>
/// Configuration binds string values (e.g. <c>"Anthropic"</c>) to this enum via the standard
/// <c>Microsoft.Extensions.Configuration</c> case-insensitive enum converter. See
/// <see cref="AiOptions"/> and <see cref="AiProviderOptions"/>.
/// </para>
/// <para>
/// Additional platform-managed providers (e.g., Azure AI Foundry under AB#683) will be
/// added the same way. The enum is the simpler default — compile-time switch completeness,
/// IDE autocomplete, no magic strings in factory dispatch.
/// </para>
/// </remarks>
public enum AiProviderId
{
    /// <summary>Anthropic Claude — first cloud provider; default in non-Development environments today (Task #545).</summary>
    Anthropic = 1,

    /// <summary>
    /// Local Ollama daemon — keyless (no API key required), used for zero-cost
    /// development and CI scenarios. Configure via <c>Ai:Providers:Ollama:BaseUrl</c>
    /// (default <c>http://localhost:11434</c>) and <c>Ai:Providers:Ollama:Model</c>
    /// (e.g., <c>llama3.1:8b</c>). Task #681 (AI backend pivot, Feature #679).
    /// </summary>
    Ollama = 2,
}
