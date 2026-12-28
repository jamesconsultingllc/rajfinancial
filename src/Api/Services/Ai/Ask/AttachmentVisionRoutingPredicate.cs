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
#pragma warning disable S2325 // Decide is intentionally instance-based: AttachmentVisionRoutingPredicate is registered as a DI singleton (ApplicationServicesRegistration.cs:50) and injected into AiMultimodalAskService by concrete type, so the call site depends on a real service object. Making Decide static would force callers to either hardcode the static type (service-locator pattern) or carry a redundant instance just to call a static method on it.
    public AiCapabilityProfile Decide(IReadOnlyCollection<AiMultimodalAttachment> attachments)
#pragma warning restore S2325
    {
        ArgumentNullException.ThrowIfNull(attachments);
        return ProfileForCount(attachments.Count);
    }

    internal static AiCapabilityProfile ProfileForCount(int attachmentCount) =>
        attachmentCount > 0 ? AiCapabilityProfile.Vision : AiCapabilityProfile.Chat;
}
