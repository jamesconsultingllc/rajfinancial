using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Fail-closed server-side gate for AI Ask attachments (AB#1137). While
/// <see cref="AiAskMultimodalOptions.AllowAttachments"/> is not explicitly <c>true</c>,
/// any request that carries an attachment is refused with
/// <see cref="AiSafetyErrorCodes.AskAttachmentsDisabled"/> (HTTP 422), because
/// attachments would otherwise reach the model provider unredacted.
/// <see cref="AiMultimodalAskService"/> calls it before routing,
/// <c>GetClient</c> and <c>DataContent</c> building.
/// </summary>
/// <remarks>
/// The refusal carries a fixed message, and its log and span tags carry only the attachment
/// count and closed-set codes, never file names, media types, bytes or the question.
/// </remarks>
internal sealed partial class AiAskAttachmentGate
{
    private const string ATTACHMENTS_DISABLED_MESSAGE = "Attachments are disabled for AI Ask.";
    private readonly ILogger<AiAskAttachmentGate> logger;
    private readonly bool allowAttachments;

    public AiAskAttachmentGate(IOptions<AiAskMultimodalOptions> options, ILogger<AiAskAttachmentGate> logger)
    {
        this.logger = logger;
        var setting = options.Value.AllowAttachments;
        allowAttachments = options.Value.AttachmentsEnabled;
        if (allowAttachments)
        {
            // Do not start forwarding files if publishing the activation warning fails.
            LogAttachmentsEnabled();
        }
        else if (setting is not null && !setting.Equals(bool.FalseString, StringComparison.OrdinalIgnoreCase))
        {
            AiAskMultimodalTelemetry.Observe(LogInvalidSetting);
        }
    }

    /// <summary>
    /// Returns when the request has no attachments or the gate is on; otherwise
    /// records the refusal and throws.
    /// </summary>
    /// <param name="attachmentCount">Number of attachments on the request.</param>
    /// <exception cref="AiSafetyInvariantViolationException">
    /// Attachments are present while the gate is off.
    /// </exception>
    internal void EnsureAllowed(int attachmentCount)
    {
        if (attachmentCount == 0 || allowAttachments)
        {
            return;
        }

        var refusal = CreateRefusal();
        var activity = AiAskMultimodalTelemetry.StartActivity(attachmentCount);
        try
        {
            activity?.SetTag(AiAskMultimodalTelemetry.TagOutcome, AiAskMultimodalTelemetry.OutcomeRejected);
            activity?.SetTag(AiAskMultimodalTelemetry.TagErrorCode, AiSafetyErrorCodes.AskAttachmentsDisabled);
            AiAskMultimodalTelemetry.Observe(() => activity?.RecordExceptionOutcome(refusal));
            AiAskMultimodalTelemetry.Observe(() => LogAttachmentsDisabled(attachmentCount));
        }
        finally
        {
            AiAskMultimodalTelemetry.StopActivity(activity);
        }
        throw refusal;
    }

    internal static AiSafetyInvariantViolationException CreateRefusal() =>
        new(AiSafetyErrorCodes.AskAttachmentsDisabled, ATTACHMENTS_DISABLED_MESSAGE);

    [LoggerMessage(EventId = 8242, Level = LogLevel.Warning,
        Message = "AI multimodal ask: request with {AttachmentCount} attachments refused before the provider because the attachment gate is off.")]
    private partial void LogAttachmentsDisabled(int attachmentCount);

    [LoggerMessage(EventId = 8243, Level = LogLevel.Warning,
        Message = "Invalid AI Ask attachment setting. Attachments remain disabled.")]
    private partial void LogInvalidSetting();

    [LoggerMessage(EventId = 8245, Level = LogLevel.Warning,
        Message = "AI Ask attachments are enabled. Allowed files are sent unredacted to the model provider.")]
    private partial void LogAttachmentsEnabled();
}
