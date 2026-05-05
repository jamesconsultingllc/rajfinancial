using Microsoft.Extensions.Options;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Default <see cref="IAiProviderCapabilities"/> backed by the
/// <c>Ai:ProviderCapabilities</c> matrix. Resolution order per provider:
/// exact <see cref="AiProviderCapabilityRow.Model"/> match, then wildcard
/// <c>"*"</c>. Missing rows surface as <see cref="InvalidOperationException"/>
/// because <see cref="AiOptionsValidator"/> guarantees completeness at startup.
/// </summary>
internal sealed class AiProviderCapabilities : IAiProviderCapabilities
{
    private readonly IOptionsMonitor<AiOptions> _options;

    public AiProviderCapabilities(IOptionsMonitor<AiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public AiStructuredOutputMode GetStructuredOutputMode(AiProviderId provider, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        var matrix = _options.CurrentValue.ProviderCapabilities;
        if (matrix is null)
        {
            throw new InvalidOperationException(
                "Ai:ProviderCapabilities is not configured (matrix is null). " +
                "Startup validation should have caught this — check Ai:ProviderCapabilities. " +
                "This can occur in test hosts or under config reload that bypasses ValidateOnStart.");
        }

        if (!matrix.TryGetValue(provider, out var rows) || rows is null || rows.Count == 0)
        {
            throw new InvalidOperationException(
                $"No capability row configured for provider '{provider}'. " +
                "Startup validation should have caught this — check Ai:ProviderCapabilities.");
        }

        var match = rows.FirstOrDefault(r =>
            string.Equals(r?.Model, model, StringComparison.Ordinal))
            ?? rows.FirstOrDefault(r => string.Equals(r?.Model, "*", StringComparison.Ordinal));

        if (match is null || match.StructuredOutputMode == AiStructuredOutputMode.Unknown)
        {
            throw new InvalidOperationException(
                $"No capability row matched ({provider}, '{model}'). " +
                "Startup validation should have caught this — check Ai:ProviderCapabilities.");
        }

        return match.StructuredOutputMode;
    }
}
