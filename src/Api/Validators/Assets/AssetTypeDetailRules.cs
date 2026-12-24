using System.Linq.Expressions;
using FluentValidation;
using FluentValidation.Results;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     The rules for metadata and protected values, shared by the create and update validators.
/// </summary>
internal static class AssetTypeDetailRules
{
    private const string UNKNOWN_FIELD = "The sensitive block accepts only accountNumber, routingNumber, ein and vin";
    private const string UNKNOWN_MEMBER = "A protected value accepts only op and value";

    internal static readonly HashSet<string> ResponseMembers = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(SensitiveValueDto.HasValue),
        nameof(SensitiveValueDto.Masked)
    };

    /// <summary>
    ///     Requires metadata, when present, to belong to the asset type and to satisfy the validator of
    ///     that type.
    /// </summary>
    public static void AddMetadataRules<T>(
        this AbstractValidator<T> validator,
        Expression<Func<T, IAssetMetadata?>> metadata,
        Func<T, AssetType> assetType)
    {
        validator.RuleFor(metadata)
            .Must((request, value) => value is null || AssetMetadataTypes.Matches(value, assetType(request)))
            .WithErrorCode(AssetErrorCodes.MetadataTypeMismatch)
            .WithMessage("Metadata must belong to the asset type");

        validator.RuleFor(metadata).SetInheritanceValidator(types =>
        {
            types.Add(new VehicleMetadataValidator());
            types.Add(new RealEstateMetadataValidator());
            types.Add(new InvestmentMetadataValidator());
            types.Add(new RetirementMetadataValidator());
            types.Add(new BankAccountMetadataValidator());
            types.Add(new InsuranceMetadataValidator());
            types.Add(new BusinessMetadataValidator());
            types.Add(new PersonalPropertyMetadataValidator());
            types.Add(new CollectibleMetadataValidator());
            types.Add(new CryptocurrencyMetadataValidator());
            types.Add(new IntellectualPropertyMetadataValidator());
            types.Add(new OtherAssetMetadataValidator());
        });
    }

    /// <summary>
    ///     Validates the protected values and allows a new routing number, EIN or VIN only on the asset
    ///     type it belongs to. Clearing is allowed on every type, so a value left from an earlier type
    ///     can be removed.
    /// </summary>
    public static void AddSensitiveRules<T>(
        this AbstractValidator<T> validator,
        Expression<Func<T, AssetSensitiveChanges?>> sensitive,
        Func<T, AssetType> assetType,
        bool isCreate)
    {
        validator.RuleFor(sensitive)
            .SetValidator(new AssetSensitiveChangesValidator(isCreate)!)
            .Custom((changes, context) =>
            {
                if (changes is null)
                    return;

                RefuseUnknownMembers(context, changes);

                var type = assetType(context.InstanceToValidate);
                RequireType(context, changes.RoutingNumber, nameof(changes.RoutingNumber), type, AssetType.BankAccount);
                RequireType(context, changes.Ein, nameof(changes.Ein), type, AssetType.Business);
                RequireType(context, changes.Vin, nameof(changes.Vin), type, AssetType.Vehicle);
            });
    }

    // A misspelled member must not pass for "keep". The members of a response are allowed, so a client
    // can send back what it received.
    private static void RefuseUnknownMembers<T>(ValidationContext<T> context, AssetSensitiveChanges changes)
    {
        if (changes.UnrecognizedMembers is { Count: > 0 })
            AddUnknownMember(context, context.PropertyPath, UNKNOWN_FIELD);

        (string Name, SensitiveFieldChange? Change)[] fields =
        [
            (nameof(changes.AccountNumber), changes.AccountNumber),
            (nameof(changes.RoutingNumber), changes.RoutingNumber),
            (nameof(changes.Ein), changes.Ein),
            (nameof(changes.Vin), changes.Vin)
        ];
        foreach (var (name, change) in fields)
        {
            if (change?.UnrecognizedMembers?.Keys.All(ResponseMembers.Contains) == false)
                AddUnknownMember(context, $"{context.PropertyPath}.{name}", UNKNOWN_MEMBER);
        }
    }

    private static void AddUnknownMember<T>(ValidationContext<T> context, string path, string message) =>
        context.AddFailure(new ValidationFailure(path, message) { ErrorCode = AssetErrorCodes.SensitiveMemberUnknown });

    private static void RequireType<T>(
        ValidationContext<T> context, SensitiveFieldChange? change, string field, AssetType actual, AssetType required)
    {
        if (change is not { Op: SensitiveFieldOperation.Replace } || actual == required)
            return;

        context.AddFailure(new ValidationFailure(
            $"{context.PropertyPath}.{field}", $"This value can only be set on an asset of type {required}")
        {
            ErrorCode = AssetErrorCodes.SensitiveFieldNotApplicable
        });
    }
}
