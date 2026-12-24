using FluentValidation;
using RajFinancial.Api.Validators.Assets;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators;

/// <summary>
///     Validator for <see cref="DisposeAssetRequest"/>. The purchase date is stored with the asset, so
///     the service compares the disposal date with it.
/// </summary>
public class DisposeAssetRequestValidator : AbstractValidator<DisposeAssetRequest>
{
    private const int MAX_NOTES_LENGTH = 2000;

    // It can already be tomorrow, in UTC terms, where the caller is.
    private static readonly TimeSpan TimeZoneTolerance = TimeSpan.FromDays(1);

    public DisposeAssetRequestValidator()
    {
        RuleFor(x => x.DisposalDate)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithErrorCode(AssetErrorCodes.DisposalDateRequired)
            .WithMessage("Disposal date is required")
            .StorableDate(AssetErrorCodes.DateOutOfRange)
            .Must(date => date <= DateTime.UtcNow + TimeZoneTolerance)
            .WithErrorCode(AssetErrorCodes.DisposalDateInFuture)
            .WithMessage("Disposal date must not be in the future");

        RuleFor(x => x.DisposalPrice)
            .GreaterThanOrEqualTo(0)
            .WithErrorCode(AssetErrorCodes.DisposalPriceNegative)
            .WithMessage("Disposal price must be greater than or equal to zero");
        RuleFor(x => x.DisposalPrice).StorableAmount();

        RuleFor(x => x.DisposalNotes)
            .MaximumLength(MAX_NOTES_LENGTH)
            .WithErrorCode(AssetErrorCodes.DisposalNotesMaxLength)
            .WithMessage("Disposal notes must not exceed 2000 characters");
    }
}
