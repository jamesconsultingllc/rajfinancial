using FluentValidation;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Validators;

/// <summary>
/// FluentValidation rules for <see cref="AiAskRequest"/> (PR-A3.5).
/// </summary>
/// <remarks>
/// Each rule is annotated with an AI-specific <c>ErrorCode</c> from
/// <see cref="AiSafetyErrorCodes"/> (e.g. <c>AI_ASK_QUESTION_REQUIRED</c>,
/// <c>AI_ASK_QUESTION_TOO_LONG</c>). These codes are visible on
/// <see cref="FluentValidation.Results.ValidationFailure.ErrorCode"/> for
/// in-process consumers (tests, future internal callers), but they are
/// <b>not</b> currently surfaced to HTTP clients: <c>ValidationExtensions</c>
/// projects rule failures to messages only, and <c>ExceptionMiddleware</c>
/// emits a top-level <c>MiddlewareErrorCodes.ValidationFailed</c> response.
/// Surfacing per-field codes to the React client is a known follow-up that
/// will update <c>ValidationExtensions</c> + <c>ExceptionMiddleware</c>
/// across all validators (out of scope for PR-A3.5).
/// </remarks>
public sealed class AiAskRequestValidator : AbstractValidator<AiAskRequest>
{
    /// <summary>Maximum allowed question length, in characters.</summary>
    public const int MaxQuestionLength = AiAskLimits.MaxQuestionLength;

    public AiAskRequestValidator()
    {
        RuleFor(x => x.Question)
            .NotEmpty()
            .WithMessage("Question is required.")
            .WithErrorCode(AiSafetyErrorCodes.AskQuestionRequired);

        RuleFor(x => x.Question)
            .MaximumLength(MaxQuestionLength)
            .When(x => !string.IsNullOrEmpty(x.Question))
            .WithMessage($"Question must be {MaxQuestionLength} characters or fewer.")
            .WithErrorCode(AiSafetyErrorCodes.AskQuestionTooLong);
    }
}
