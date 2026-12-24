using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of business ownership assets.
/// </summary>
internal sealed class BusinessMetadataValidator : AbstractValidator<BusinessMetadata>
{
    private const int MAX_REGISTRATIONS = 100;
    private const string NAICS_PATTERN = @"\A[0-9]{6}\z";
    private const string DUNS_PATTERN = @"\A[0-9]{9}\z";

    public BusinessMetadataValidator()
    {
        RuleFor(x => x.EntityType).KnownValue();
        RuleFor(x => x.OwnershipPercent)
            .ExclusiveBetween(0d, double.PositiveInfinity)
            .WithErrorCode(AssetErrorCodes.MetadataFieldOutOfRange)
            .WithMessage("{PropertyName} must be greater than zero")
            .UpTo(MetadataRules.MaxPercent);
        RuleFor(x => x.NaicsCode).Format(NAICS_PATTERN, "a 6-digit code");
        RuleFor(x => x.DunsNumber).Format(DUNS_PATTERN, "a 9-digit number");
        RuleFor(x => x.Industry).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.FoundedDate).StorableDate();
        RuleFor(x => x.AnnualRevenue).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.NumberOfEmployees).UpTo(MetadataRules.MaxCount);
        RuleFor(x => x.Registrations).MaxItems(MAX_REGISTRATIONS);
        RuleForEach(x => x.Registrations).Required().SetValidator(new StateRegistrationValidator());
    }
}
