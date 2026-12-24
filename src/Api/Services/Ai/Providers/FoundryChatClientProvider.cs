using Azure.AI.OpenAI;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// <see cref="IChatClientProvider"/> for Azure AI Foundry / Azure OpenAI (Task #683).
/// </summary>
/// <remarks>
/// <para>
/// Foundry is keyless: no <see cref="AiProviderOptions.ApiKeyEnvVar"/> is required.
/// Authentication flows through <see cref="DefaultAzureCredential"/> — System-Assigned
/// Managed Identity on Functions in Staging/Prod, <c>az login</c> in Development. The
/// Function App's MI must be granted the <i>Cognitive Services OpenAI User</i> role on
/// the Azure AI / OpenAI resource (provisioned in the companion Bicep PR).
/// </para>
/// <para>
/// <see cref="AiProviderOptions.BaseUrl"/> is required and must be an absolute https URI
/// pointing at the Azure OpenAI resource (e.g. <c>https://&lt;resource&gt;.openai.azure.com/</c>).
/// Unlike Anthropic and Ollama, there is no SDK default endpoint — every Azure OpenAI
/// resource has a unique hostname. <see cref="AiProviderOptions.Model"/> is the Azure
/// deployment name, not the underlying model id. In this repo the deployment
/// name matches the underlying model name post-AB#687 (e.g., a deployment
/// named <c>gpt-5-mini</c> serving the <c>gpt-5-mini</c> model). Other
/// environments may suffix deployment names (e.g., <c>gpt-5-mini-prod</c>)
/// — both shapes are supported; the value here is always the deployment name.
/// </para>
/// <para>
/// <b>Capability matrix coupling:</b> whatever string is set as
/// <c>Ai:Providers:Foundry:Model</c> must also have a matching row in
/// <c>Ai:ProviderCapabilities:Foundry</c> (an exact-key entry OR a wildcard
/// <c>"*"</c> row); <c>AiOptionsValidator</c> fails closed at startup otherwise.
/// Suffixing the deployment name (e.g., <c>gpt-5-mini-prod</c>) without also
/// adding the matching capability key — or a <c>"*"</c> fallback — will block
/// the host from starting. See <c>src/Api/Services/Ai/AiOptionsValidator.cs</c>.
/// </para>
/// <para>
/// The returned <see cref="IChatClient"/> wraps <see cref="AzureOpenAIClient"/>'s chat
/// client via the <c>Microsoft.Extensions.AI.OpenAI</c> adapter, then is decorated with
/// <see cref="OpenTelemetryChatClientBuilderExtensions.UseOpenTelemetry"/> on the
/// <c>RajFinancial.Api.Ai</c> ActivitySource so traffic emits the same span/metric shape
/// as the Anthropic and Ollama providers.
/// </para>
/// </remarks>
internal sealed partial class FoundryChatClientProvider(
    ILogger<FoundryChatClientProvider> logger) : IChatClientProvider
{
    public AiProviderId Id => AiProviderId.Foundry;

    public IChatClient CreateClient(AiProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new InvalidOperationException(
                "Ai:Providers:Foundry:Model must be a non-empty Azure OpenAI deployment name " +
                "(e.g., 'gpt-5-mini'). Set it to the deployment name, not the underlying model id.");
        }

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            throw new InvalidOperationException(
                "Ai:Providers:Foundry:BaseUrl is required and must be the Azure OpenAI resource " +
                "endpoint (e.g., 'https://<resource>.openai.azure.com/'). There is no SDK default.");
        }

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"Ai:Providers:Foundry:BaseUrl must be an absolute https URI. Received: '{RedactBaseUrlForLog(options.BaseUrl)}'.");
        }

        var credential = CredentialFactory();
        var azureClient = CreateAzureClient(endpoint, credential);
        IChatClient innerClient = azureClient.GetChatClient(options.Model).AsIChatClient();
        var instrumented = BuildPipeline(innerClient, options);

#pragma warning disable CA1873 // LogProviderInitialized fires once per provider per app start; RedactBaseUrlForLog cost is negligible.
        LogProviderInitialized(options.Model, RedactBaseUrlForLog(options.BaseUrl));
#pragma warning restore CA1873
        return instrumented;
    }

    /// <summary>
    /// Factory for the <see cref="TokenCredential"/> used to authenticate against Azure
    /// OpenAI. Defaults to <see cref="DefaultAzureCredential"/>. Exposed as <c>internal</c>
    /// so unit tests can substitute a fake credential without invoking the real MI/CLI
    /// auth flow.
    /// </summary>
    internal Func<TokenCredential> CredentialFactory { get; init; } =
        static () => new DefaultAzureCredential();

    /// <summary>
    /// Constructs the underlying <see cref="AzureOpenAIClient"/>. Exposed as
    /// <c>internal static</c> so tests in the same assembly can substitute via
    /// <c>InternalsVisibleTo</c> if needed. The SDK itself does not make any
    /// network calls during construction, so a real client constructed against
    /// a fake URL is safe in tests; the seam exists primarily to document the
    /// single point where the SDK type is constructed.
    /// </summary>
    internal static AzureOpenAIClient CreateAzureClient(Uri endpoint, TokenCredential credential) =>
        new(endpoint, credential);

    /// <summary>
    /// Returns a log-safe representation of the configured BaseUrl. Strips userinfo and
    /// query string in case a proxy/signed URL is configured. Matches the redaction
    /// performed by <see cref="AnthropicChatClientProvider.RedactBaseUrlForLog"/> and
    /// <see cref="OllamaChatClientProvider.RedactBaseUrlForLog"/>.
    /// </summary>
    internal static string RedactBaseUrlForLog(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return "<unset>";
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsed))
        {
            return "<invalid>";
        }

        var builder = new UriBuilder(parsed)
        {
            UserName = string.Empty,
            Password = string.Empty,
            Query = string.Empty,
            Fragment = string.Empty,
        };

        return builder.Uri.GetLeftPart(UriPartial.Path);
    }

    /// <summary>
    /// Wraps an inner <see cref="IChatClient"/> with the production observability +
    /// option-defaulting middleware, matching the Anthropic and Ollama providers' pipeline
    /// shape so providers are interchangeable. <c>UseFunctionInvocation()</c> is
    /// intentionally NOT added here — <see cref="ChatClientFactory"/> installs it
    /// centrally with the scope-forwarding FunctionInvoker.
    /// </summary>
    internal static IChatClient BuildPipeline(IChatClient inner, AiProviderOptions options) =>
        new ChatClientBuilder(inner)
            .UseOpenTelemetry(
                loggerFactory: null,
                sourceName: ObservabilityDomains.Ai)
            .ConfigureOptions(o => o.ModelId ??= options.Model)
            .Build();
}
