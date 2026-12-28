using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one investment position.
/// </summary>
internal sealed class HoldingValidator : AbstractValidator<Holding>
{
    public HoldingValidator()
    {
        RuleFor(x => x.Ticker).RequiredText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.Name).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.HoldingType).KnownValue();
        RuleFor(x => x.Shares).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.CostBasis).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.CurrentPrice).UpTo(MetadataRules.MaxAmount);
    }
}
