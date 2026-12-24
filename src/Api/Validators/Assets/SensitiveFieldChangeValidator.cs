using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates one change to a protected value. Messages never contain the value.
/// </summary>
internal sealed class SensitiveFieldChangeValidator : AbstractValidator<SensitiveFieldChange>
{
    /// <param name="isCreate">Whether the asset is being created, when only a replacement makes sense.</param>
    /// <param name="hasValidFormat">The format check of the field.</param>
    /// <param name="formatErrorCode">The error code for a value that fails the check.</param>
    /// <param name="formatMessage">The message for a value that fails the check.</param>
    public SensitiveFieldChangeValidator(
        bool isCreate, Func<string?, bool> hasValidFormat, string formatErrorCode, string formatMessage,
        string createdKind = "an asset")
    {
        RuleFor(x => x.Op)
            .Cascade(CascadeMode.Stop)
            .IsInEnum()
            .WithErrorCode(AssetErrorCodes.SensitiveOperationInvalid)
            .WithMessage("Operation must be keep, replace or clear")
            .Must(op => !isCreate || op == SensitiveFieldOperation.Replace)
            .WithErrorCode(AssetErrorCodes.SensitiveOperationInvalid)
            .WithMessage($"Operation must be replace when {createdKind} is created");

        RuleFor(x => x.Value)
            .Must(string.IsNullOrEmpty)
            .When(x => x.Op != SensitiveFieldOperation.Replace)
            .WithErrorCode(AssetErrorCodes.SensitiveValueUnexpected)
            .WithMessage("A value is only allowed with the replace operation");

        RuleFor(x => x.Value)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithErrorCode(AssetErrorCodes.SensitiveValueRequired)
            .WithMessage("A value is required with the replace operation")
            .Must(value => !SensitiveValueRules.IsMasked(value))
            .WithErrorCode(AssetErrorCodes.SensitiveValueMasked)
            .WithMessage("A masked value cannot be stored; send the full value or keep the stored one")
            .Must(hasValidFormat)
            .WithErrorCode(formatErrorCode)
            .WithMessage(formatMessage)
            .When(x => x.Op == SensitiveFieldOperation.Replace);
    }
}
