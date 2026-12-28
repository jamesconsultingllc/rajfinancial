using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one state registration.
/// </summary>
internal sealed class StateRegistrationValidator : AbstractValidator<StateRegistration>
{
    private const string STATE_PATTERN = @"\A[A-Za-z]{2}\z";

    public StateRegistrationValidator()
    {
        RuleFor(x => x.State)
            .RequiredText(MetadataRules.CodeMaxLength)
            .Format(STATE_PATTERN, "a 2-letter state code");
        RuleFor(x => x.FilingDate).StorableDate();
        RuleFor(x => x.SosNumber).OptionalText(MetadataRules.CodeMaxLength);
    }
}
