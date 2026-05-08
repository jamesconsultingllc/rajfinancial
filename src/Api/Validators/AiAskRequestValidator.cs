using FluentValidation;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Validators;

/// <summary>
/// FluentValidation rules for <see cref="AiAskRequest"/> (PR-A3.5).
/// </summary>
/// <remarks>
/// Emits AI-specific error codes from <see cref="AiSafetyErrorCodes"/> (not
/// <c>MiddlewareErrorCodes.ValidationFailed</c>) so the React client can map
/// each rejection to a localized AI-flow message.
/// </remarks>
public sealed class AiAskRequestValidator : AbstractValidator<AiAskRequest>
{
    /// <summary>Maximum allowed question length, in characters.</summary>
    public const int MaxQuestionLength = 2000;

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
