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
    /// <remarks>
    /// Unless <see cref="AiAskMultimodalOptions.AllowAttachments"/> is explicitly <c>true</c>,
    /// a request that carries any attachment is refused before anything reaches
    /// the provider with <c>AI_ASK_ATTACHMENTS_DISABLED</c> (HTTP 422). Text-only requests
    /// are unaffected. (AB#1137)
    /// </remarks>
    /// <param name="request">Parsed, validated multimodal request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AiAnsweredQuestion> AskAsync(AiMultimodalAskRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Submits a request and processes its answer before completing its telemetry span.
    /// </summary>
    /// <param name="request">Parsed, validated multimodal request.</param>
    /// <param name="processAnswer">Asynchronous answer processing to complete before the span is enriched.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AiAnsweredQuestion> AskAsync(
        AiMultimodalAskRequest request, Func<AiAnsweredQuestion, Task> processAnswer, CancellationToken cancellationToken);
}
