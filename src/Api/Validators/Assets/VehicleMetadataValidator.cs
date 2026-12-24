using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of vehicle assets.
/// </summary>
internal sealed class VehicleMetadataValidator : AbstractValidator<VehicleMetadata>
{
    public VehicleMetadataValidator()
    {
        RuleFor(x => x.Make).RequiredText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Model).RequiredText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Year).FourDigitYear();
        RuleFor(x => x.Mileage).UpTo(MetadataRules.MaxCount);
        RuleFor(x => x.Color).OptionalText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.LicensePlate).OptionalText(MetadataRules.CodeMaxLength);
    }
}
