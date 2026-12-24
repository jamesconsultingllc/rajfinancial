using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of one vesting event.
/// </summary>
internal sealed class VestingEventValidator : AbstractValidator<VestingEvent>
{
    public VestingEventValidator()
    {
        RuleFor(x => x.Date).StorableDate();
        RuleFor(x => x.Shares).UpTo(MetadataRules.MaxAmount);
    }
}
