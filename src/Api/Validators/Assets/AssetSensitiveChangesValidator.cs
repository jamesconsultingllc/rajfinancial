using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates the protected values an asset request changes.
/// </summary>
internal sealed class AssetSensitiveChangesValidator : AbstractValidator<AssetSensitiveChanges>
{
    private static readonly SensitiveChangeErrorCodes ErrorCodes = new(
        AssetErrorCodes.SensitiveOperationInvalid,
        AssetErrorCodes.SensitiveValueRequired,
        AssetErrorCodes.SensitiveValueUnexpected,
        AssetErrorCodes.SensitiveValueMasked);

    /// <param name="isCreate">Whether the asset is being created.</param>
    public AssetSensitiveChangesValidator(bool isCreate)
    {
        RuleFor(x => x.AccountNumber!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsAccountNumber,
            ErrorCodes,
            AssetErrorCodes.AccountNumberMaxLength,
            $"Account number must not exceed {SensitiveValueRules.AccountNumberMaxLength} characters"));

        RuleFor(x => x.RoutingNumber!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsRoutingNumber,
            ErrorCodes,
            AssetErrorCodes.RoutingNumberInvalid,
            "Routing number must be a valid 9-digit ABA routing number"));

        RuleFor(x => x.Ein!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsEin,
            ErrorCodes,
            AssetErrorCodes.EinInvalid,
            "EIN must have the form XX-XXXXXXX"));

        RuleFor(x => x.Vin!).SetValidator(new SensitiveFieldChangeValidator(
            isCreate,
            SensitiveValueRules.IsVin,
            ErrorCodes,
            AssetErrorCodes.VinInvalid,
            "VIN must have 17 letters and digits, without I, O and Q"));
    }
}
