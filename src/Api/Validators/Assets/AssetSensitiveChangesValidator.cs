using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the protected values an asset request changes.
/// </summary>
internal sealed class AssetSensitiveChangesValidator : AbstractValidator<AssetSensitiveChanges>
{
    /// <param name="isCreate">Whether the asset is being created.</param>
    public AssetSensitiveChangesValidator(bool isCreate)
    {
        RuleFor(x => x.AccountNumber!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsAccountNumber,
            AssetErrorCodes.AccountNumberMaxLength,
            $"Account number must not exceed {SensitiveValueRules.AccountNumberMaxLength} characters"));

        RuleFor(x => x.RoutingNumber!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsRoutingNumber,
            AssetErrorCodes.RoutingNumberInvalid,
            "Routing number must be a valid 9-digit ABA routing number"));

        RuleFor(x => x.Ein!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsEin,
            AssetErrorCodes.EinInvalid,
            "EIN must have the form XX-XXXXXXX"));

        RuleFor(x => x.Vin!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsVin,
            AssetErrorCodes.VinInvalid,
            "VIN must have 17 letters and digits, without I, O and Q"));
    }
}
