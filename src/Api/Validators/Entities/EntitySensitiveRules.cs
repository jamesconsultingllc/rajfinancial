using System.Text.Json;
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
    private const string MISPLACED_IN_METADATA =
        "A protected value is not accepted here. Send it as sensitive.ein with the replace operation";

    private static readonly SensitiveChangeErrorCodes ErrorCodes = new(
        EntityErrorCodes.SensitiveOperationInvalid,
        EntityErrorCodes.SensitiveValueRequired,
        EntityErrorCodes.SensitiveValueUnexpected,
        EntityErrorCodes.SensitiveValueMasked);

    public static void AddEntitySensitiveRules<T>(
        this AbstractValidator<T> validator,
        Func<T, BusinessEntityMetadata?> business,
        Func<T, TrustEntityMetadata?> trust,
        Func<T, EntitySensitiveChanges?> changes,
        Func<T, Dictionary<string, JsonElement>?> unrecognized,
        bool isCreate)
    {
        validator.RuleFor(x => business(x))
            .Must(metadata => metadata?.RetiredEin is null && !HoldsMisplacedValue(metadata?.UnrecognizedMembers))
            .WithErrorCode(EntityErrorCodes.SensitiveValueMisplaced)
            .WithMessage(MISPLACED_IN_METADATA)
            .OverridePropertyName("Business.Ein");

        validator.RuleFor(x => trust(x))
            .Must(metadata => metadata?.RetiredEin is null && !HoldsMisplacedValue(metadata?.UnrecognizedMembers))
            .WithErrorCode(EntityErrorCodes.SensitiveValueMisplaced)
            .WithMessage(MISPLACED_IN_METADATA)
            .OverridePropertyName("Trust.Ein");

        validator.RuleFor(x => unrecognized(x))
            .Must(members => !HoldsEin(members))
            .WithErrorCode(EntityErrorCodes.SensitiveValueMisplaced)
            .WithMessage(ProtectedValueDetector.UseEin)
            .OverridePropertyName("Ein");

        // A misspelled member must not pass for "keep". The members of a response are allowed, so a
        // client can send back what it received.
        validator.RuleFor(x => changes(x))
            .Must(block => block?.UnrecognizedMembers is not { Count: > 0 })
            .WithErrorCode(EntityErrorCodes.SensitiveMemberUnknown)
            .WithMessage("The sensitive block accepts only ein")
            .Must(block => block?.Ein?.UnrecognizedMembers?.Keys.All(AssetTypeDetailRules.ResponseMembers.Contains) != false)
            .WithErrorCode(EntityErrorCodes.SensitiveMemberUnknown)
            .WithMessage("A protected value accepts only op and value")
            .OverridePropertyName("Sensitive");

        validator.RuleFor(x => changes(x) == null ? null : changes(x)!.Ein)
            .SetValidator(new SensitiveFieldChangeValidator(
                isCreate,
                SensitiveValueRules.IsEin,
                ErrorCodes,
                EntityErrorCodes.EinInvalid,
                "EIN must have the form XX-XXXXXXX",
                createdKind: "an entity")!)
            .OverridePropertyName("Sensitive.Ein");
    }

    private static bool HoldsEin(Dictionary<string, JsonElement>? members) =>
        members?.Keys.Any(name => ProtectedValueDetector.AdviceForName(name) == ProtectedValueDetector.UseEin) == true;

    // A sensitive block inside the metadata would otherwise be ignored, which reads as "keep".
    private static bool HoldsMisplacedValue(Dictionary<string, JsonElement>? members) =>
        HoldsEin(members)
        || members?.Keys.Contains(nameof(CreateEntityRequest.Sensitive), StringComparer.OrdinalIgnoreCase) == true;
}
