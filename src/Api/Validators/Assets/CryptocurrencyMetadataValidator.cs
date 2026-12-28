using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the metadata of cryptocurrency assets.
/// </summary>
internal sealed class CryptocurrencyMetadataValidator : AbstractValidator<CryptocurrencyMetadata>
{
    private const int MAX_HOLDINGS = 1000;

    public CryptocurrencyMetadataValidator()
    {
        RuleFor(x => x.WalletType).KnownValue();
        RuleFor(x => x.Holdings)
            .NotEmpty()
            .WithErrorCode(AssetErrorCodes.MetadataFieldRequired)
            .WithMessage("At least one holding is required")
            .MaxItems(MAX_HOLDINGS);
        RuleForEach(x => x.Holdings).Required().SetValidator(new CryptoHoldingValidator());
    }
}
