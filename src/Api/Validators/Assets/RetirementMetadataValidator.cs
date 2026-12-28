using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of retirement account assets.
/// </summary>
internal sealed class RetirementMetadataValidator : AbstractValidator<RetirementMetadata>
{
    private const int MAX_TIERS = 20;

    public RetirementMetadataValidator()
    {
        RuleFor(x => x.AccountType).KnownValue();
        RuleFor(x => x.EmployerMatchTiers).MaxItems(MAX_TIERS);
        RuleForEach(x => x.EmployerMatchTiers).Required().SetValidator(new EmployerMatchTierValidator());
        RuleFor(x => x.VestingPercent).UpTo(MetadataRules.MaxPercent);
        RuleFor(x => x.VestingScheduleMonths).UpTo(MetadataRules.MaxMonths);
        RuleFor(x => x.ProjectedAnnualContribution).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.Salary).UpTo(MetadataRules.MaxAmount);
    }
}
