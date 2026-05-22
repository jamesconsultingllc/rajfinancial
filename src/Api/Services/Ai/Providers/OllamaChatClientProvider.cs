using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// <see cref="IChatClientProvider"/> for a local Ollama daemon (Task #681, Feature #679).
/// </summary>
/// <remarks>
/// <para>
/// Ollama is keyless: no <see cref="AiProviderOptions.ApiKeyEnvVar"/> is required. The provider
/// authenticates implicitly via the local HTTP daemon. Configure
/// <see cref="AiProviderOptions.BaseUrl"/> when the daemon is not on the default
/// <c>http://localhost:11434</c>, and pin <see cref="AiProviderOptions.Model"/> to a model
/// that supports tool calling (e.g., <c>llama3.1:8b</c>).
/// </para>
/// <para>
/// <b>Spike note (PR #129, 2026-05-14):</b> <see cref="OllamaApiClient"/> implements both
/// <see cref="IChatClient"/> and <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/>, so
/// calling <c>.AsBuilder()</c> directly is ambiguous. The provider takes the chat-client
/// type explicitly via the local variable below to disambiguate before wrapping with
/// observability + option-defaulting middleware.
/// </para>
/// <para>
/// The returned <see cref="IChatClient"/> is decorated with
/// <see cref="OpenTelemetryChatClientBuilderExtensions.UseOpenTelemetry"/> on the
/// <c>RajFinancial.Api.Ai</c> ActivitySource so dev calls emit the same span/metric shape
/// as the prod (Anthropic/Foundry) path.
/// </para>
/// </remarks>
internal sealed partial class OllamaChatClientProvider(
    ILogger<OllamaChatClientProvider> logger) : IChatClientProvider
{
    /// <summary>
    /// Default Ollama daemon endpoint. Used when <see cref="AiProviderOptions.BaseUrl"/> is null
    /// or empty. Matches the Ollama project's documented default (`ollama serve` on
    /// <c>http://localhost:11434</c>).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S1075:URIs should not be hardcoded",
        Justification = "Loopback default endpoint documented by the Ollama project; not a deployment URL. Overridable via Ai:Providers:Ollama:BaseUrl.")]
    internal const string DefaultBaseUrl = "http://localhost:11434";

    public AiProviderId Id => AiProviderId.Ollama;

    public IChatClient CreateClient(AiProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new InvalidOperationException(
                "Ai:Providers:Ollama:Model must be a non-empty model id " +
                "(e.g., 'llama3.1:8b'). Pull the model with `ollama pull <model>` first.");
        }

        var baseUrl = string.IsNullOrWhiteSpace(options.BaseUrl) ? DefaultBaseUrl : options.BaseUrl;

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"Ai:Providers:Ollama:BaseUrl must be an absolute http or https URI. Received: '{baseUrl}'.");
        }

        // Spike caveat: OllamaApiClient implements IChatClient AND IEmbeddingGenerator;
        // typing the local as IChatClient avoids .AsBuilder() ambiguity downstream.
        IChatClient ollamaClient = new OllamaApiClient(endpoint, options.Model);
        var instrumented = BuildPipeline(ollamaClient, options);

#pragma warning disable CA1873 // LogProviderInitialized fires once per provider per app start; RedactBaseUrlForLog cost is negligible.
        LogProviderInitialized(options.Model, RedactBaseUrlForLog(baseUrl));
#pragma warning restore CA1873
        return instrumented;
    }

    /// <summary>
    /// Returns a log-safe representation of the configured BaseUrl. Strips userinfo and
    /// query string in case a proxy/signed URL is configured. Matches the redaction
    /// performed by <see cref="AnthropicChatClientProvider.RedactBaseUrlForLog"/>.
    /// </summary>
    internal static string RedactBaseUrlForLog(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return "<sdk-default>";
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
    /// option-defaulting middleware, matching the Anthropic provider's pipeline shape so
    /// providers are interchangeable. <c>UseFunctionInvocation()</c> is intentionally
    /// NOT added here — <see cref="ChatClientFactory"/> installs it centrally with the
    /// scope-forwarding FunctionInvoker.
    /// </summary>
    internal static IChatClient BuildPipeline(IChatClient inner, AiProviderOptions options) =>
        new ChatClientBuilder(inner)
            .UseOpenTelemetry(
                loggerFactory: null,
                sourceName: ObservabilityDomains.Ai)
            .ConfigureOptions(o => o.ModelId ??= options.Model)
            .Build();
}
