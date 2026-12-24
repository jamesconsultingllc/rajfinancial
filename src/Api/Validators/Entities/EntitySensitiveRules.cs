using FluentValidation;
using RajFinancial.Api.Validators.Assets;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Business;
using RajFinancial.Shared.Contracts.Entities.Trust;

namespace RajFinancial.Api.Validators.Entities;

/// <summary>
///     The rules for protected values that creating and updating an entity share. No message repeats
///     what was sent.
/// </summary>
internal static class EntitySensitiveRules
{
    private const string RETIRED_EIN =
        "ein is no longer accepted here. Send it as sensitive.ein with the replace operation";

    public static void AddEntitySensitiveRules<T>(
        this AbstractValidator<T> validator,
        Func<T, BusinessEntityMetadata?> business,
        Func<T, TrustEntityMetadata?> trust,
        Func<T, EntitySensitiveChanges?> changes,
        bool isCreate)
    {
        validator.RuleFor(x => business(x))
            .Must(metadata => metadata?.RetiredEin is null)
            .WithMessage(RETIRED_EIN)
            .OverridePropertyName("Business.Ein");

        validator.RuleFor(x => trust(x))
            .Must(metadata => metadata?.RetiredEin is null)
            .WithMessage(RETIRED_EIN)
            .OverridePropertyName("Trust.Ein");

        validator.RuleFor(x => changes(x) == null ? null : changes(x)!.Ein)
            .SetValidator(new SensitiveFieldChangeValidator(
                isCreate,
                SensitiveValueRules.IsEin,
                AssetErrorCodes.EinInvalid,
                "EIN must have the form XX-XXXXXXX",
                createdKind: "an entity")!)
            .OverridePropertyName("Sensitive.Ein");
    }
}
