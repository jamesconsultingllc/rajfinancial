using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// <see cref="DelegatingChatClient"/> that tags the ambient <see cref="Activity"/> with
/// <c>ai.deployment</c> on every request. Lets callers and reviewers see — without
/// reading config — which deployment served any given AI span.
/// </summary>
/// <remarks>
/// <para>
/// Installed by <see cref="ChatClientFactory"/> as part of <c>BuildPipeline</c>, layered
/// outside the OpenTelemetry instrumentation source so the tag lands on the per-request
/// activity created by the consumer (e.g., <c>AiAskService</c>) rather than only on
/// the inner <c>UseOpenTelemetry</c> spans.
/// </para>
/// <para>
/// <b>Cardinality:</b> the deployment value is configuration, not user input — bounded
/// by the number of provider deployments wired into the host. Safe as a span tag.
/// </para>
/// <para>
/// <b>AB#686 acceptance:</b>
/// <c>ChatClientFactoryProfileTests.Factory_routes_chat_and_vision_to_distinct_deployment_tags</c>
/// drives a single <see cref="ChatClientFactory"/> through both
/// <see cref="AiCapabilityProfile.Chat"/> and <see cref="AiCapabilityProfile.Vision"/>
/// and asserts the per-request <see cref="Activity"/> ends up with the chat deployment
/// for chat requests and the vision deployment for vision requests.
/// </para>
/// </remarks>
internal sealed class DeploymentTaggingChatClient : DelegatingChatClient
{
    /// <summary>
    /// OpenTelemetry-style attribute name. Generic — applies to any provider, not just
    /// Foundry — so we do not key Application Insights queries off a Foundry-specific tag.
    /// </summary>
    public const string DeploymentTag = "ai.deployment";

    private readonly string _deployment;

    public DeploymentTaggingChatClient(IChatClient innerClient, string deployment)
        : base(innerClient)
    {
        ArgumentNullException.ThrowIfNull(innerClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(deployment);
        _deployment = deployment;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        TagCurrentActivity();
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        TagCurrentActivity();
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TagCurrentActivity() =>
        Activity.Current?.SetTag(DeploymentTag, _deployment);
}
