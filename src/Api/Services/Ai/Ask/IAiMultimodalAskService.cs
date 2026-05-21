using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Routes a parsed multimodal Ask request through the appropriate (chat or vision)
/// citation-validated pipeline and returns the validated answer. (AB#688)
/// </summary>
public interface IAiMultimodalAskService
{
    /// <summary>
    /// Submits the user's question + attachments to the AI provider chosen by
    /// <see cref="AttachmentVisionRoutingPredicate"/> and returns the validated answer.
    /// </summary>
    /// <param name="request">Parsed, validated multimodal request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AiAnsweredQuestion> AskAsync(AiMultimodalAskRequest request, CancellationToken cancellationToken);
}
