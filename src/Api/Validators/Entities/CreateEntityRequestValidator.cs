using FluentValidation;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Validators.Entities;

/// <summary>
///     Validator for <see cref="CreateEntityRequest"/>.
/// </summary>
public class CreateEntityRequestValidator : AbstractValidator<CreateEntityRequest>
{
    public CreateEntityRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .WithErrorCode(EntityErrorCodes.NameRequired)
            .WithMessage("Entity name is required")
            .MaximumLength(200)
            .WithErrorCode(EntityErrorCodes.NameMaxLength)
            .WithMessage("Entity name must not exceed 200 characters");

        RuleFor(x => x.Type)
            .NotNull()
            .WithErrorCode(EntityErrorCodes.TypeRequired)
            .WithMessage("Entity type is required")
            .IsInEnum()
            .When(x => x.Type.HasValue, ApplyConditionTo.CurrentValidator)
            .WithErrorCode(EntityErrorCodes.TypeInvalid)
            .WithMessage("Invalid entity type");

        RuleFor(x => x.Slug)
            .MaximumLength(200)
            .When(x => !string.IsNullOrWhiteSpace(x.Slug))
            .WithErrorCode(EntityErrorCodes.SlugMaxLength)
            .WithMessage("Slug must not exceed 200 characters");

        RuleFor(x => x.Slug)
            .Matches("^[a-z0-9-]+$")
            .When(x => !string.IsNullOrWhiteSpace(x.Slug))
            .WithErrorCode(EntityErrorCodes.SlugInvalid)
            .WithMessage("Slug must contain only lowercase letters, digits, and hyphens");

        RuleFor(x => x.Trust!)
            .SetValidator(TrustMetadataValidator.Instance)
            .When(x => x.Type == EntityType.Trust);

        this.AddEntitySensitiveRules(x => x.Business, x => x.Trust, x => x.Sensitive,
            x => x.UnrecognizedMembers, isCreate: true);
    }
}
