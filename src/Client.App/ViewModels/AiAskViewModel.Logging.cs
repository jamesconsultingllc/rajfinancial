// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.ViewModels;

using Microsoft.Extensions.Logging;

/// <summary>
/// Source-generated logging for <see cref="AiAskViewModel"/>.
/// EventIds reserved in the 40300-40309 range (Client.App AI surface) per
/// <c>ClientObservabilityDomains</c> documentation (Client.App owns 40000-49999).
/// </summary>
public sealed partial class AiAskViewModel
{
    [LoggerMessage(EventId = 40300, Level = LogLevel.Information,
        Message = "AI Ask: received answer with {CitationCount} citations")]
    private partial void LogAskAnswered(int citationCount);

    [LoggerMessage(EventId = 40301, Level = LogLevel.Warning,
        Message = "AI Ask: API call failed with status {StatusCode}")]
    private partial void LogAskFailedApi(Exception ex, int statusCode);

    [LoggerMessage(EventId = 40302, Level = LogLevel.Error,
        Message = "AI Ask: unexpected error while submitting question")]
    private partial void LogAskFailedUnexpected(Exception ex);
}
