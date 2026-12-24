using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Validates one custom field. A field named after a protected value is rejected, because custom
///     fields are stored and returned as plain metadata.
/// </summary>
internal sealed class CustomFieldValidator : AbstractValidator<CustomField>
{
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "accountNumber",
        "accountNo",
        "policyNumber",
        "policyNo",
        "routingNumber",
        "routingNo",
        "abaNumber",
        "ein",
        "employerIdentificationNumber",
        "vin",
        "vinNumber",
        "vehicleIdentificationNumber"
    };

    public CustomFieldValidator()
    {
        RuleFor(x => x.Key)
            .RequiredText(MetadataRules.CodeMaxLength)
            .Must(key => !NamesProtectedValue(key))
            .WithErrorCode(AssetErrorCodes.MetadataSensitiveValue)
            .WithMessage("Account, policy and routing numbers, EINs and VINs must be sent in the sensitive block");

        RuleFor(x => x.Value).RequiredText(MetadataRules.TextMaxLength);
    }

    private static bool NamesProtectedValue(string? key) =>
        key is not null && ProtectedNames.Contains(string.Concat(key.Where(char.IsLetter)));
}
