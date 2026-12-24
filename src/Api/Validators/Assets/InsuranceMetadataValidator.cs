using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of insurance policy assets.
/// </summary>
internal sealed class InsuranceMetadataValidator : AbstractValidator<InsuranceMetadata>
{
    private const int MAX_RIDERS = 50;

    public InsuranceMetadataValidator()
    {
        RuleFor(x => x.PolicyType).KnownValue();
        RuleFor(x => x.CashValue).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.DeathBenefit).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.PremiumAmount).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.PremiumFrequency).KnownValue();
        RuleFor(x => x.PolicyStartDate).StorableDate();
        RuleFor(x => x.PolicyEndDate).StorableDate();
        RuleFor(x => x.Riders).MaxItems(MAX_RIDERS);
        RuleForEach(x => x.Riders).Required().SetValidator(new PolicyRiderValidator());
        RuleFor(x => x.DividendOption).KnownValue();
        RuleFor(x => x.AnnualDividend).UpTo(MetadataRules.MaxAmount);
    }
}
