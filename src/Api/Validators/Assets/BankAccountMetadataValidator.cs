using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of bank account assets.
/// </summary>
internal sealed class BankAccountMetadataValidator : AbstractValidator<BankAccountMetadata>
{
    public BankAccountMetadataValidator()
    {
        RuleFor(x => x.BankAccountType).KnownValue();
        RuleFor(x => x.Apy).UpTo(MetadataRules.MaxPercent);
        RuleFor(x => x.MaturityDate).StorableDate();
        RuleFor(x => x.Term).UpTo(MetadataRules.MaxMonths);
    }
}
