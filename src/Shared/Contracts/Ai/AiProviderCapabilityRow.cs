namespace RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Capability declaration for a single (provider, model) pair. Bound from
/// <c>Ai:ProviderCapabilities:&lt;ProviderKey&gt;</c> sections. The row's
/// <see cref="StructuredOutputMode"/> drives B2 safety enforcement (AB#649 AC2).
/// </summary>
public sealed class AiProviderCapabilityRow
{
    /// <summary>
    /// Model identifier this row applies to. MUST match the
    /// <see cref="AiProviderOptions.Model"/> configured for the provider, or be
    /// <c>"*"</c> to apply to every model under the provider (used only when the
    /// provider's structured-output behavior is uniform across models).
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// How the (provider, model) pair handles structured output. Required;
    /// <see cref="AiStructuredOutputMode.Unknown"/> is rejected at startup.
    /// </summary>
    public AiStructuredOutputMode StructuredOutputMode { get; set; }
}
