using Microsoft.Extensions.Logging;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Citation;

/// <summary>
/// Source-generated logging for <see cref="CitationValidatingChatClient"/>.
/// EventId 8101 reserved for B2 AC1 (citation validation rejection); EventId
/// 8108 reserved for streaming-not-supported rejections.
/// </summary>
/// <remarks>
/// PII guard (B2 v3 fix #5 / v4 fix #6): the EventId 8101 template only
/// references the allowlisted <see cref="ValidationFailure"/> field names —
/// <c>FailureKind</c>, <c>ReasonCode</c>, <c>Category</c>, <c>LengthBucket</c> —
/// plus provider id and caller subject hash. Raw response text, deserialized
/// payload values, and exception messages are NEVER part of this log site.
/// Architecture tests scan this template to enforce the invariant.
/// </remarks>
internal sealed partial class CitationValidatingChatClient
{
    [LoggerMessage(
        EventId = 8101,
        Level = LogLevel.Warning,
        Message = "AI response failed citation validation: provider={ProviderId} kind={FailureKind} reason={ReasonCode} category={Category} lengthBucket={LengthBucket} callerHash={CallerSubjectHash}")]
    private partial void LogCitationValidationFailed(
        AiProviderId providerId,
        FailureKind failureKind,
        string reasonCode,
        TokenCategory category,
        TokenLengthBucket lengthBucket,
        string? callerSubjectHash);

    [LoggerMessage(
        EventId = 8108,
        Level = LogLevel.Warning,
        Message = "AI streaming response rejected: citation validation requires buffered responses. provider={ProviderId}")]
    private partial void LogStreamingRejected(AiProviderId providerId);
}
