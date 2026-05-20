namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Per-provider AI configuration. Bound from <c>Ai:Providers:&lt;ProviderId&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// This type is configuration data only — no runtime behavior, no key resolution. The factory
/// (<c>IChatClientFactory</c>, Task #397) is responsible for translating <see cref="ApiKeyEnvVar"/>
/// into the actual secret at the moment a client is requested for providers that require one.
/// Storing the resolved secret here would (a) keep it in memory for the
/// lifetime of the options snapshot, (b) make rotation harder, and (c) conflate config with
/// secrets management.
/// </para>
/// <para>
/// All properties are mutable to support <c>IOptions</c> binding. Treat instances as immutable
/// after construction.
/// </para>
/// </remarks>
public sealed class AiProviderOptions
{
    /// <summary>
    /// Default model identifier used when a caller does not specify one. Provider-specific
    /// (e.g., <c>"claude-sonnet-4-5"</c> for Anthropic). Required.
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// Optional model identifier used when a caller requests
    /// <see cref="AiCapabilityProfile.Vision"/>. When <c>null</c>, the provider does not
    /// expose a separate vision deployment and any
    /// <c>IChatClientFactory.GetClient(AiProviderId, AiCapabilityProfile.Vision)</c>
    /// call against this provider throws <see cref="System.InvalidOperationException"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Foundry usage (AB#686):</b> set this to the Azure OpenAI deployment name that
    /// serves a multimodal model (e.g., <c>"gpt-5"</c>) while
    /// <see cref="Model"/> stays on a cheaper text-only deployment (e.g.,
    /// <c>"gpt-5-mini"</c>). The startup validator requires a matching capability-matrix
    /// row when <see cref="VisionModel"/> is set.
    /// </para>
    /// <para>
    /// Provider-agnostic by design — any future provider that exposes a separate vision
    /// deployment / model id can opt in without further surface changes.
    /// </para>
    /// </remarks>
    public string? VisionModel { get; set; }

    /// <summary>
    /// Name of the environment variable that holds this provider's API key. The factory
    /// resolves this to the actual secret at client construction time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Nullable on purpose.</b> Only providers that authenticate with a static API key
    /// (e.g., Anthropic with <c>ANTHROPIC_API_KEY</c>) need this. Providers that authenticate
    /// differently leave this <c>null</c>:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Ollama — local daemon, no auth.</description></item>
    ///   <item><description>Azure AI Foundry — Managed Identity / <c>TokenCredential</c>, no env var.</description></item>
    /// </list>
    /// <para>
    /// The startup validator (<c>AiOptionsValidator</c>) only requires this property for providers
    /// in its <c>ProvidersRequiringApiKey</c> set, so adding a keyless provider does not require a
    /// shape change here.
    /// </para>
    /// </remarks>
    public string? ApiKeyEnvVar { get; set; }

    /// <summary>
    /// Optional override for the provider's base URL. <c>null</c> uses the SDK default
    /// (e.g., <c>https://api.anthropic.com/v1</c> for Anthropic). Useful for self-hosted
    /// gateways, on-prem proxies, or testing against a stub.
    /// </summary>
    public string? BaseUrl { get; set; }
}
