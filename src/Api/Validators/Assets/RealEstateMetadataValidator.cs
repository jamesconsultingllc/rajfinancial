using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of real estate assets.
/// </summary>
internal sealed class RealEstateMetadataValidator : AbstractValidator<RealEstateMetadata>
{
    private const int ZIP_CODE_MAX_LENGTH = 20;
    private const int MAX_ROOMS = 10_000;
    private const string COUNTRY_PATTERN = @"\A[A-Za-z]{2,3}\z";

    public RealEstateMetadataValidator()
    {
        RuleFor(x => x.Address).RequiredText(MetadataRules.NameMaxLength);
        RuleFor(x => x.Address2).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.City).RequiredText(MetadataRules.NameMaxLength);
        RuleFor(x => x.State).RequiredText(MetadataRules.CodeMaxLength);
        RuleFor(x => x.ZipCode).RequiredText(ZIP_CODE_MAX_LENGTH);
        RuleFor(x => x.Country).RequiredText(MetadataRules.CodeMaxLength).Format(COUNTRY_PATTERN, "a 2 or 3 letter country code");
        RuleFor(x => x.PropertyType).KnownValue();
        RuleFor(x => x.SquareFeet).UpTo(MetadataRules.MaxCount);
        RuleFor(x => x.YearBuilt).FourDigitYear();
        RuleFor(x => x.LotSizeAcres).UpTo(MetadataRules.MaxAmount);
        RuleFor(x => x.Bedrooms).UpTo(MAX_ROOMS);
        RuleFor(x => x.Bathrooms).UpTo((double)MAX_ROOMS);
    }
}
