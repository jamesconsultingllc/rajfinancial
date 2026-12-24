using FluentValidation.TestHelper;
using RajFinancial.Api.Validators;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Validators;

/// <summary>Unit tests for <see cref="AiAskRequestValidator"/>.</summary>
public class AiAskRequestValidatorTests
{
    private readonly AiAskRequestValidator validator = new();

    [Fact]
    public void Validate_MinimalValidRequest_Passes()
    {
        var request = new AiAskRequest { Question = "What is my net worth?" };

        var result = validator.TestValidate(request);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_EmptyQuestion_FailsWithRequiredCode()
    {
        var request = new AiAskRequest { Question = string.Empty };

        var result = validator.TestValidate(request);

        result.ShouldHaveValidationErrorFor(x => x.Question)
            .WithErrorCode(AiSafetyErrorCodes.AskQuestionRequired);
    }

    [Fact]
    public void Validate_WhitespaceQuestion_FailsWithRequiredCode()
    {
        var request = new AiAskRequest { Question = "   " };

        var result = validator.TestValidate(request);

        result.ShouldHaveValidationErrorFor(x => x.Question)
            .WithErrorCode(AiSafetyErrorCodes.AskQuestionRequired);
    }

    [Fact]
    public void Validate_QuestionAtMaxLength_Passes()
    {
        var request = new AiAskRequest
        {
            Question = new string('a', AiAskRequestValidator.MaxQuestionLength)
        };

        var result = validator.TestValidate(request);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_QuestionOverMax_FailsWithTooLongCode()
    {
        var request = new AiAskRequest
        {
            Question = new string('a', AiAskRequestValidator.MaxQuestionLength + 1)
        };

        var result = validator.TestValidate(request);

        result.ShouldHaveValidationErrorFor(x => x.Question)
            .WithErrorCode(AiSafetyErrorCodes.AskQuestionTooLong);
    }
}
