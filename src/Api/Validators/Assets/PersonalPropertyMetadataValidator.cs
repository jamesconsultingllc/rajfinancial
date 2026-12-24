using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of personal property assets.
/// </summary>
internal sealed class PersonalPropertyMetadataValidator : AbstractValidator<PersonalPropertyMetadata>
{
    public PersonalPropertyMetadataValidator()
    {
        RuleFor(x => x.Category).KnownValue();
        RuleFor(x => x.CustomCategory).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Condition).KnownValue();
        RuleFor(x => x.SerialNumber).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.Brand).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.ModelNumber).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.LastAppraisalDate).StorableDate();
        RuleFor(x => x.AppraiserName).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.InsuredValue).UpTo(MetadataRules.MaxAmount);
    }
}
