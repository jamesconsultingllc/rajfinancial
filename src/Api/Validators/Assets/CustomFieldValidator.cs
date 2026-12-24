using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates one custom field. A field that looks like a protected value is rejected, because custom
///     fields are stored and returned as plain metadata. This guards against mistakes and is not a
///     guarantee; see <see cref="ProtectedValueDetector"/>.
/// </summary>
internal sealed class CustomFieldValidator : AbstractValidator<CustomField>
{
    public CustomFieldValidator()
    {
        RuleFor(x => x.Key)
            .Cascade(CascadeMode.Stop)
            .RequiredText(MetadataRules.CodeMaxLength)
            .Must(key => ProtectedValueDetector.AdviceForName(key) is null)
            .WithErrorCode(AssetErrorCodes.MetadataSensitiveValue)
            .WithMessage(field => ProtectedValueDetector.AdviceForName(field.Key)!);

        RuleFor(x => x.Value)
            .Cascade(CascadeMode.Stop)
            .RequiredText(MetadataRules.TextMaxLength)
            .Must(value => ProtectedValueDetector.AdviceForValue(value) is null)
            .WithErrorCode(AssetErrorCodes.MetadataSensitiveValue)
            .WithMessage(field => ProtectedValueDetector.AdviceForValue(field.Value)!);
    }
}
