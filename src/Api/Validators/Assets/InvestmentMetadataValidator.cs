using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of investment account assets.
/// </summary>
internal sealed class InvestmentMetadataValidator : AbstractValidator<InvestmentMetadata>
{
    private const int MAX_ENTRIES = 1000;

    public InvestmentMetadataValidator()
    {
        RuleFor(x => x.AccountType).KnownValue();
        RuleFor(x => x.Holdings).MaxItems(MAX_ENTRIES);
        RuleForEach(x => x.Holdings).Required().SetValidator(new HoldingValidator());
        RuleFor(x => x.GrantDate).StorableDate();
        RuleFor(x => x.TotalSharesGranted).UpTo(MetadataRules.MaxCount);
        RuleFor(x => x.SharesVested).UpTo(MetadataRules.MaxCount);
        RuleFor(x => x.VestingSchedule).MaxItems(MAX_ENTRIES);
        RuleForEach(x => x.VestingSchedule).Required().SetValidator(new VestingEventValidator());
        RuleFor(x => x.Ticker).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.GrantPricePerShare).UpTo(MetadataRules.MaxAmount);

        When(x => x.AccountType == InvestmentAccountType.Rsu, () =>
        {
            RuleFor(x => x.GrantDate).Required();
            RuleFor(x => x.TotalSharesGranted).Required();
        });
    }
}
