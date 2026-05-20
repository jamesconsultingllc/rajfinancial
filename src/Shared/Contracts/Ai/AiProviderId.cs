namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Identifies a built-in AI provider.
/// </summary>
/// <remarks>
/// <para>
/// The enum is the authoritative dispatch key for <c>IChatClientFactory</c> implementations.
/// Today it supports three providers: <see cref="Foundry"/> (Azure AI Foundry / Azure OpenAI;
/// keyless via Managed Identity; default in non-Development environments under AB#683/AB#687),
/// <see cref="Ollama"/> (local daemon, keyless; default in Development), and
/// <see cref="Anthropic"/> (cloud, API-key authenticated; available as a fallback only — no
/// longer the platform default). Bringing a new provider online is a four-step change: add the
/// enum value, add a provider package, register an <c>IChatClientProvider</c> via DI, and add a
/// capability row to <c>Ai:ProviderCapabilities</c>.
/// </para>
/// <para>
/// Configuration binds string values (e.g. <c>"Anthropic"</c>) to this enum via the standard
/// <c>Microsoft.Extensions.Configuration</c> case-insensitive enum converter. See
/// <see cref="AiOptions"/> and <see cref="AiProviderOptions"/>.
/// </para>
/// <para>
/// The enum is the simpler default — compile-time switch completeness, IDE autocomplete,
/// no magic strings in factory dispatch.
/// </para>
/// </remarks>
public enum AiProviderId
{
    /// <summary>Anthropic Claude — cloud provider available as a fallback option; no longer the platform default (superseded by <see cref="Foundry"/> in non-Development environments per AB#683/AB#687).</summary>
    Anthropic = 1,

    /// <summary>
    /// Local Ollama daemon — keyless (no API key required), used for zero-cost
    /// development and CI scenarios. Configure via <c>Ai:Providers:Ollama:BaseUrl</c>
    /// (default <c>http://localhost:11434</c>) and <c>Ai:Providers:Ollama:Model</c>
    /// (e.g., <c>llama3.1:8b</c>). Task #681 (AI backend pivot, Feature #679).
    /// </summary>
    Ollama = 2,

    /// <summary>
    /// Azure AI Foundry (Azure OpenAI deployment) — keyless. Authenticates via
    /// <c>DefaultAzureCredential</c> (Managed Identity in Staging/Prod,
    /// <c>az login</c> in Development). Configure via <c>Ai:Providers:Foundry:BaseUrl</c>
    /// (Azure OpenAI endpoint, e.g. <c>https://&lt;resource&gt;.openai.azure.com/</c>) and
    /// <c>Ai:Providers:Foundry:Model</c> (the Azure deployment name, e.g. <c>gpt-5-mini</c>).
    /// Task #683 (AI backend pivot, Feature #679).
    /// </summary>
    Foundry = 3,
}
