using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of intellectual property assets.
/// </summary>
internal sealed class IntellectualPropertyMetadataValidator : AbstractValidator<IntellectualPropertyMetadata>
{
    public IntellectualPropertyMetadataValidator()
    {
        RuleFor(x => x.IpType).KnownValue();
        RuleFor(x => x.RegistrationNumber).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.Jurisdiction).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.FilingDate).StorableDate();
        RuleFor(x => x.IssueDate).StorableDate();
        RuleFor(x => x.ExpirationDate).StorableDate();
        RuleFor(x => x.Status).KnownValue();
        RuleFor(x => x.Licensee).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.RoyaltyRate).UpTo(MetadataRules.MaxPercent);
        RuleFor(x => x.AnnualRevenue).UpTo(MetadataRules.MaxAmount);
    }
}
