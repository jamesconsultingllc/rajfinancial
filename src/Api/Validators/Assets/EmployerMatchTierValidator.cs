using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one employer match tier.
/// </summary>
internal sealed class EmployerMatchTierValidator : AbstractValidator<EmployerMatchTier>
{
    public EmployerMatchTierValidator()
    {
        RuleFor(x => x.MatchPercent).UpTo(MetadataRules.MaxRate);
        RuleFor(x => x.OnFirst).UpTo(MetadataRules.MaxPercent);
    }
}
