using FluentValidation;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Trust;

namespace RajFinancial.Api.Validators.Entities;

/// <summary>Cross-field Trust rules shared by creation and authorized updates.</summary>
internal sealed class TrustMetadataValidator : AbstractValidator<TrustEntityMetadata>
{
    internal static readonly TrustMetadataValidator Instance = new();

    private TrustMetadataValidator()
    {
        RuleFor(t => t)
            .Must(t => !(t.CreationMethod == TrustCreationMethod.Testamentary
                         && t.Category != TrustCategory.Irrevocable))
            .WithErrorCode(EntityErrorCodes.TrustTestamentaryMustBeIrrevocable)
            .WithMessage("Testamentary trusts must be irrevocable");

        RuleFor(t => t)
            .Must(t => t.Type != TrustType.Other
                       || !string.IsNullOrWhiteSpace(t.OtherTypeDescription))
            .WithErrorCode(EntityErrorCodes.TrustOtherTypeDescriptionRequired)
            .WithMessage("OtherTypeDescription is required when Trust.Type is Other");

        RuleFor(t => t)
            .Must(t => !(t.TaxStatus == TrustTaxStatus.Grantor
                         && t.IncomeTreatment.HasValue))
            .WithErrorCode(EntityErrorCodes.TrustGrantorCannotHaveIncomeTreatment)
            .WithMessage("IncomeTreatment does not apply to grantor trusts");
    }

    internal void ValidateUpdate(TrustEntityMetadata trust)
    {
        var result = Validate(trust);
        if (!result.IsValid)
        {
            throw new Middleware.ValidationException(result.Errors[0].ErrorMessage, new Dictionary<string, object>
            {
                [nameof(UpdateEntityRequest.Trust)] = result.Errors.Select(e => e.ErrorMessage).ToList()
            });
        }
    }
}
