namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Caller-supplied hint that selects the deployment / model variant used by
/// <c>IChatClientFactory.GetClient(AiProviderId, AiCapabilityProfile)</c>.
/// </summary>
/// <remarks>
/// <para>
/// The factory does NOT inspect <c>ChatMessage.Contents</c> to decide which deployment
/// to use; the caller is responsible for picking the right profile. Keeping the
/// decision at the call site keeps the factory free of request-shape parsing and
/// makes routing decisions explicit and testable in the consumer.
/// </para>
/// <para>
/// <b>AB#686 (narrow):</b> only the dispatch surface is delivered. Per-feature
/// attachment-presence predicates and the multimodal endpoint that produces
/// <c>Vision</c> requests live under sibling task AB#688.
/// </para>
/// </remarks>
public enum AiCapabilityProfile
{
    /// <summary>
    /// Text-only chat. Default for every existing call site. Resolves to
    /// <see cref="AiProviderOptions.Model"/>.
    /// </summary>
    Chat = 0,

    /// <summary>
    /// Multimodal: requests that include image and/or PDF parts. Resolves to
    /// <see cref="AiProviderOptions.VisionModel"/> (if configured); otherwise the
    /// factory throws <see cref="System.InvalidOperationException"/>.
    /// </summary>
    Vision = 1,
}
