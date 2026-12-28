using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Functions.Ai;

/// <summary>
/// Preserve middleware status mappings without forwarding raw messages, inner exceptions,
/// arbitrary error codes or validation details into the response, metrics or invocation logs.
/// </summary>
internal static class MultimodalAskFailure
{
    private const string ASK_FAILURE = "AI Ask request failed.";
    private const string ASK_TIMEOUT = "AI Ask request timed out.";

    internal static Exception Sanitize(Exception failure) => failure switch
    {
        BusinessRuleException { ErrorCode: AiSafetyErrorCodes.AskAttachmentsDisabled } =>
            AiAskAttachmentGate.CreateRefusal(),
        BusinessRuleException { ErrorCode: AiSafetyErrorCodes.CitationValidationFailed
            or AiSafetyErrorCodes.ProviderLacksStructuredOutput or AiSafetyErrorCodes.StreamingNotSupported
            or AiSafetyErrorCodes.EntityScopeViolation or AiSafetyErrorCodes.WriteRequiresPreview } rule =>
            new AiSafetyInvariantViolationException(rule.ErrorCode, ASK_FAILURE),
        BusinessRuleException => new BusinessRuleException(AiSafetyErrorCodes.AskRejected, ASK_FAILURE),
        ConflictException => new ConflictException(AiSafetyErrorCodes.AskRejected, ASK_FAILURE),
        NotFoundException => new NotFoundException(AiSafetyErrorCodes.AskRejected, ASK_FAILURE),
        ValidationException => new ValidationException(ASK_FAILURE),
        UnauthorizedException => new UnauthorizedException(),
        ForbiddenException => new ForbiddenException(),
        DbUpdateConcurrencyException => new DbUpdateConcurrencyException(ASK_FAILURE),
        ConfigurationException => new ConfigurationException(ASK_FAILURE),
        RateLimitedException limit => new RateLimitedException(limit.RetryAfter, limit.StoreUnavailable, limit.Window),
        OperationCanceledException or TimeoutException => new TimeoutException(ASK_TIMEOUT),
        _ => new InvalidOperationException(ASK_FAILURE),
    };
}
