using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// The Anthropic provider and telemetry settings that AI options validation requires, so tests that
/// build the real AI registration reach the confirm-token storage settings under test.
/// </summary>
internal static class RequiredAiSettings
{
    public const string Model = "claude-sonnet-4-5";

    // A fictitious variable name rather than the provider's real one, so nothing these tests build can read a real key.
    public const string ApiKeyEnvironmentVariable = "EXAMPLE_TEST_AI_API_KEY_UNSET";
    private const int SecretLength = 32;

    public static IReadOnlyDictionary<string, string?> AnthropicProvider { get; } = new Dictionary<string, string?>
    {
        ["Ai:DefaultProvider"] = nameof(AiProviderId.Anthropic),
        ["Ai:Providers:Anthropic:Model"] = Model,
        ["Ai:Providers:Anthropic:ApiKeyEnvVar"] = ApiKeyEnvironmentVariable,
        ["Ai:ProviderCapabilities:Anthropic:0:Model"] = Model,
        ["Ai:ProviderCapabilities:Anthropic:0:StructuredOutputMode"] =
            nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput),
        ["AiTelemetryRedactor:MerchantHashSecret"] = new string('p', SecretLength),
        ["AiTelemetryRedactor:HmacPrefixLength"] = "12",
        ["Ai:Telemetry:MerchantHashSecret"] = new string('q', SecretLength),
    };
}
