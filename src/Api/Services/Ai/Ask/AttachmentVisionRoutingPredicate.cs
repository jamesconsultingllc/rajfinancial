using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Decides whether a multimodal Ask request should route through the chat or vision
/// deployment based purely on the parsed attachment list. Sealed and stateless.
/// </summary>
/// <remarks>
/// <para>
/// Explicit AB#688 acceptance-criteria item: the routing decision lives in its own
/// noun-named class — not as a private static on the multimodal service — so it is
/// independently testable and follows the project's "no private statics on services"
/// architecture rule.
/// </para>
/// <para>
/// Rule: any non-empty attachment list routes to <see cref="AiCapabilityProfile.Vision"/>;
/// otherwise <see cref="AiCapabilityProfile.Chat"/>. The MIME allow-list at the parser
/// guarantees every attachment is image/* or application/pdf, both of which are vision-only
/// modalities for the providers we support.
/// </para>
/// </remarks>
internal sealed class AttachmentVisionRoutingPredicate
{
    /// <summary>
    /// Returns the capability profile to use for a multimodal request.
    /// </summary>
    /// <param name="attachments">
    /// The validated attachments parsed off the request. Must be non-null; an empty
    /// collection is the legitimate text-only case.
    /// </param>
#pragma warning disable S2325 // Decide is intentionally instance-based: registered as a singleton service for DI so callers depend on the predicate by interface, not via a static call site.
    public AiCapabilityProfile Decide(IReadOnlyCollection<AiMultimodalAttachment> attachments)
#pragma warning restore S2325
    {
        ArgumentNullException.ThrowIfNull(attachments);
        return attachments.Count > 0 ? AiCapabilityProfile.Vision : AiCapabilityProfile.Chat;
    }
}
