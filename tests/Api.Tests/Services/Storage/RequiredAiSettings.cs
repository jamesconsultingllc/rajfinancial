using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// The Anthropic provider and telemetry settings that AI options validation requires, so tests that
/// build the real AI registration reach the confirm-token storage settings under test.
/// </summary>
internal static class RequiredAiSettings
{
    public const string DefaultProviderKey = "Ai:DefaultProvider";
    public const string ProviderModelKey = "Ai:Providers:Anthropic:Model";
    public const string ProviderApiKeyEnvVarKey = "Ai:Providers:Anthropic:ApiKeyEnvVar";
    public const string CapabilityModelKey = "Ai:ProviderCapabilities:Anthropic:0:Model";
    public const string CapabilityStructuredOutputModeKey = "Ai:ProviderCapabilities:Anthropic:0:StructuredOutputMode";
    public const string RedactorMerchantHashSecretKey = "AiTelemetryRedactor:MerchantHashSecret";
    public const string RedactorHmacPrefixLengthKey = "AiTelemetryRedactor:HmacPrefixLength";

    public const string Model = "claude-sonnet-4-5";

    // A fictitious variable name rather than the provider's real one, so nothing these tests build can read a real key.
    public const string ApiKeyEnvironmentVariable = "EXAMPLE_TEST_AI_API_KEY_UNSET";

    /// <summary>The secret length the telemetry redactor options require.</summary>
    public const int SecretLength = 32;

    public const string HmacPrefixLength = "12";

    public static IReadOnlyDictionary<string, string?> AnthropicProvider { get; } = new Dictionary<string, string?>
    {
        [DefaultProviderKey] = nameof(AiProviderId.Anthropic),
        [ProviderModelKey] = Model,
        [ProviderApiKeyEnvVarKey] = ApiKeyEnvironmentVariable,
        [CapabilityModelKey] = Model,
        [CapabilityStructuredOutputModeKey] = nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput),
        [RedactorMerchantHashSecretKey] = new string('p', SecretLength),
        [RedactorHmacPrefixLengthKey] = HmacPrefixLength,
        ["Ai:Telemetry:MerchantHashSecret"] = new string('q', SecretLength),
    };
}
