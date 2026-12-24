using FluentValidation;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of assets of type Other.
/// </summary>
internal sealed class OtherAssetMetadataValidator : AbstractValidator<OtherAssetMetadata>
{
    private const int MAX_CUSTOM_FIELDS = 50;

    public OtherAssetMetadataValidator()
    {
        RuleFor(x => x.Category).OptionalText(MetadataRules.NameMaxLength);
        RuleFor(x => x.CustomFields).MaxItems(MAX_CUSTOM_FIELDS);
        RuleForEach(x => x.CustomFields).Required().SetValidator(new CustomFieldValidator());
    }
}
