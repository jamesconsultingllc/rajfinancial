using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one cryptocurrency position.
/// </summary>
internal sealed class CryptoHoldingValidator : AbstractValidator<CryptoHolding>
{
    public CryptoHoldingValidator()
    {
        RuleFor(x => x.CoinSymbol).RequiredText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.CoinName).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Quantity).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.CostBasis).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.CurrentPrice).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.StakingApy).UpTo(MetadataRules.MaxRate);
    }
}
