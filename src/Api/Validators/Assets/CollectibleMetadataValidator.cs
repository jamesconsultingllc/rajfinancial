using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of collectible assets.
/// </summary>
internal sealed class CollectibleMetadataValidator : AbstractValidator<CollectibleMetadata>
{
    public CollectibleMetadataValidator()
    {
        RuleFor(x => x.Category).KnownValue();
        RuleFor(x => x.CustomCategory).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Condition).KnownValue();
        RuleFor(x => x.Provenance).OptionalText(MetadataRules.TextMaxLength);
        RuleFor(x => x.SerialNumber).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.CertificationBody).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.CertificationNumber).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.Grade).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.Edition).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Artist).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.LastAppraisalDate).StorableDate();
        RuleFor(x => x.AppraiserName).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.InsuredValue).UpTo(MetadataRules.MaxAmount);
    }
}
