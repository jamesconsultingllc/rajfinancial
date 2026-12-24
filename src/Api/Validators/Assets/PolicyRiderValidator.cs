using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one policy rider.
/// </summary>
internal sealed class PolicyRiderValidator : AbstractValidator<PolicyRider>
{
    public PolicyRiderValidator()
    {
        RuleFor(x => x.RiderType).KnownValue();
        RuleFor(x => x.Name).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Value).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.AnnualCost).UpTo(MetadataRules.MaxAmount);
    }
}
