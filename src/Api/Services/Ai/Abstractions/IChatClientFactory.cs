using Microsoft.Extensions.AI;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Abstractions;

/// <summary>
/// Resolves a <see cref="IChatClient"/> for a configured AI provider.
/// </summary>
/// <remarks>
/// <para>
/// This is the single entry point for every consumer of AI in the application. Vertical
/// Features (D1 Assets, D2 Accounts &amp; Transactions, etc.) call into the factory rather
/// than constructing provider-specific clients themselves. That isolation is what lets:
/// </para>
/// <list type="bullet">
///   <item><description>Providers be swapped without touching consumers.</description></item>
///   <item><description>B1's tool-calling host (Feature #648) wrap the returned client with
///   tool registration uniformly across providers.</description></item>
///   <item><description>B2's safety middleware (Feature #649 — citations, scope enforcement,
///   preview/confirm) decorate the pipeline once instead of being per-provider.</description></item>
/// </list>
/// <para>
/// Implementations are registered as singletons. The returned <see cref="IChatClient"/> may
/// itself be a singleton or transient depending on the provider's thread-safety; consumers
/// must not assume either.
/// </para>
/// <para>
/// <b>Foundation-PR scope (Feature #396):</b> the factory resolves clients only. It does
/// <i>not</i> register MCP tools or apply safety middleware. Safety concerns layer on top
/// of <see cref="IChatClient"/> in subsequent Features and must not leak into this
/// contract.
/// </para>
/// <para>
/// When an <c>IAiToolRegistry</c> with at least one registered tool is bound, the factory
/// transparently applies <c>UseFunctionInvocation()</c> on top of the provider's pipeline
/// so the model's tool-call responses are dispatched to the registered <see cref="AIFunction"/>s.
/// Per-tool telemetry is emitted by a decorator wrapping each tool, independent of the
/// chat-client middleware order. Note: installing the middleware is automatic, but
/// callers must still advertise the available tools to the model on each request by
/// populating <c>ChatOptions.Tools</c> (typically with <c>IAiToolRegistry.GetByScope(scope)</c>);
/// without that, the model has nothing to call and the middleware is a no-op.
/// </para>
/// </remarks>
public interface IChatClientFactory
{
    /// <summary>
    /// Returns a chat client for the application's default provider
    /// (<see cref="AiOptions.DefaultProvider"/>).
    /// </summary>
    /// <returns>A configured <see cref="IChatClient"/> ready for use.</returns>
    /// <exception cref="InvalidOperationException">
    /// The default provider is not present in <see cref="AiOptions.Providers"/>, or its
    /// configuration is incomplete (missing model, missing API key reference, etc.).
    /// </exception>
    IChatClient GetClient();

    /// <summary>
    /// Returns a chat client for an explicitly-named provider.
    /// </summary>
    /// <param name="providerId">The provider to resolve.</param>
    /// <returns>A configured <see cref="IChatClient"/> ready for use.</returns>
    /// <exception cref="InvalidOperationException">
    /// The named provider is not configured, or its configuration is incomplete.
    /// </exception>
    IChatClient GetClient(AiProviderId providerId);

    /// <summary>
    /// Returns a chat client for the given provider and capability profile.
    /// </summary>
    /// <param name="providerId">The provider to resolve.</param>
    /// <param name="profile">
    /// The capability profile. <see cref="AiCapabilityProfile.Chat"/> resolves to the
    /// provider's <see cref="AiProviderOptions.Model"/>; <see cref="AiCapabilityProfile.Vision"/>
    /// resolves to <see cref="AiProviderOptions.VisionModel"/> (and throws if that is unset).
    /// </param>
    /// <remarks>
    /// <para>
    /// Clients are cached separately per <c>(providerId, profile)</c> pair so the chat and
    /// vision pipelines do not share an <see cref="IChatClient"/> instance — each pipeline
    /// is built once against its own deployment.
    /// </para>
    /// <para>
    /// <b>AB#686 (narrow):</b> the factory does not parse the request shape — the caller
    /// chooses the profile. Callers in the multimodal Ask flow (AB#688) are expected to
    /// inspect attachments and pass <see cref="AiCapabilityProfile.Vision"/> when any
    /// image/PDF part is present.
    /// </para>
    /// </remarks>
    /// <returns>A configured <see cref="IChatClient"/> ready for use.</returns>
    /// <exception cref="InvalidOperationException">
    /// The named provider is not configured; the configuration is incomplete; or
    /// <paramref name="profile"/> is <see cref="AiCapabilityProfile.Vision"/> and the
    /// provider has no <see cref="AiProviderOptions.VisionModel"/> configured.
    /// </exception>
    IChatClient GetClient(AiProviderId providerId, AiCapabilityProfile profile);

    /// <summary>
    /// Returns a chat client for the application's default provider
    /// (<see cref="AiOptions.DefaultProvider"/>) at the given capability profile.
    /// </summary>
    /// <param name="profile">
    /// The capability profile. See <see cref="GetClient(AiProviderId, AiCapabilityProfile)"/>
    /// for resolution semantics.
    /// </param>
    /// <returns>A configured <see cref="IChatClient"/> ready for use.</returns>
    /// <exception cref="InvalidOperationException">
    /// The default provider is missing or incomplete; or <paramref name="profile"/> is
    /// <see cref="AiCapabilityProfile.Vision"/> and the default provider has no
    /// <see cref="AiProviderOptions.VisionModel"/> configured.
    /// </exception>
    IChatClient GetClient(AiCapabilityProfile profile);
}
