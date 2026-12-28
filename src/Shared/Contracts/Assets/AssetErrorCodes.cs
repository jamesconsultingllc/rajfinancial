namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     Error codes returned by asset validation and service operations.
///     Referenced by both API validators and client-side localization.
/// </summary>
public static class AssetErrorCodes
{
    // =========================================================================
    // Required fields
    // =========================================================================

    public const string NameRequired = "ASSET_NAME_REQUIRED";
    public const string UsefulLifeRequired = "ASSET_USEFUL_LIFE_REQUIRED";

    // =========================================================================
    // Max length
    // =========================================================================

    public const string NameMaxLength = "ASSET_NAME_MAX_LENGTH";
    public const string DescriptionMaxLength = "ASSET_DESCRIPTION_MAX_LENGTH";
    public const string LocationMaxLength = "ASSET_LOCATION_MAX_LENGTH";
    public const string AccountNumberMaxLength = "ASSET_ACCOUNT_NUMBER_MAX_LENGTH";
    public const string InstitutionNameMaxLength = "ASSET_INSTITUTION_NAME_MAX_LENGTH";

    // =========================================================================
    // Invalid values
    // =========================================================================

    public const string TypeInvalid = "ASSET_TYPE_INVALID";
    public const string DepreciationMethodInvalid = "ASSET_DEPRECIATION_METHOD_INVALID";
    public const string UsefulLifeInvalid = "ASSET_USEFUL_LIFE_INVALID";

    // =========================================================================
    // Numeric constraints
    // =========================================================================

    public const string ValueNegative = "ASSET_VALUE_NEGATIVE";
    public const string AmountOutOfRange = "ASSET_AMOUNT_OUT_OF_RANGE";
    public const string DateOutOfRange = "ASSET_DATE_OUT_OF_RANGE";
    public const string PurchasePriceNegative = "ASSET_PURCHASE_PRICE_NEGATIVE";
    public const string SalvageValueNegative = "ASSET_SALVAGE_VALUE_NEGATIVE";
    public const string MarketValueNegative = "ASSET_MARKET_VALUE_NEGATIVE";

    // =========================================================================
    // Disposal
    // =========================================================================

    public const string DisposalDateRequired = "ASSET_DISPOSAL_DATE_REQUIRED";
    public const string DisposalDateInFuture = "ASSET_DISPOSAL_DATE_IN_FUTURE";
    public const string DisposalPriceNegative = "ASSET_DISPOSAL_PRICE_NEGATIVE";
    public const string DisposalNotesMaxLength = "ASSET_DISPOSAL_NOTES_MAX_LENGTH";

    // =========================================================================
    // Type-specific metadata
    // =========================================================================

    public const string MetadataTypeMismatch = "ASSET_METADATA_TYPE_MISMATCH";
    public const string MetadataFieldRequired = "ASSET_METADATA_FIELD_REQUIRED";
    public const string MetadataFieldInvalid = "ASSET_METADATA_FIELD_INVALID";
    public const string MetadataFieldMaxLength = "ASSET_METADATA_FIELD_MAX_LENGTH";
    public const string MetadataFieldOutOfRange = "ASSET_METADATA_FIELD_OUT_OF_RANGE";
    public const string MetadataTooManyItems = "ASSET_METADATA_TOO_MANY_ITEMS";
    public const string MetadataSensitiveValue = "ASSET_METADATA_SENSITIVE_VALUE";

    // =========================================================================
    // Protected values
    // =========================================================================

    public const string SensitiveOperationInvalid = "ASSET_SENSITIVE_OPERATION_INVALID";
    public const string SensitiveValueRequired = "ASSET_SENSITIVE_VALUE_REQUIRED";
    public const string SensitiveValueUnexpected = "ASSET_SENSITIVE_VALUE_UNEXPECTED";
    public const string SensitiveValueMasked = "ASSET_SENSITIVE_VALUE_MASKED";
    public const string SensitiveValueMisplaced = "ASSET_SENSITIVE_VALUE_MISPLACED";
    public const string SensitiveMemberUnknown = "ASSET_SENSITIVE_MEMBER_UNKNOWN";
    public const string SensitiveFieldNotApplicable = "ASSET_SENSITIVE_FIELD_NOT_APPLICABLE";
    public const string RoutingNumberInvalid = "ASSET_ROUTING_NUMBER_INVALID";
    public const string EinInvalid = "ASSET_EIN_INVALID";
    public const string VinInvalid = "ASSET_VIN_INVALID";

    // =========================================================================
    // Service-level errors
    // =========================================================================

    public const string NotFound = "ASSET_NOT_FOUND";

    // =========================================================================
    // Depreciation schedule (422)
    // =========================================================================

    public const string NotDepreciable = "ASSET_NOT_DEPRECIABLE";
    public const string DepreciationMethodUnsupported = "ASSET_DEPRECIATION_METHOD_UNSUPPORTED";
    public const string DepreciationDataMissing = "ASSET_DEPRECIATION_DATA_MISSING";
    public const string DepreciationLifeTooLong = "ASSET_DEPRECIATION_LIFE_TOO_LONG";
    public const string DepreciationSalvageNotBelowCost = "ASSET_DEPRECIATION_SALVAGE_NOT_BELOW_COST";

    /// <summary>400 - the query string has a parameter the endpoint does not support.</summary>
    public const string QueryParameterUnknown = "ASSET_QUERY_PARAMETER_UNKNOWN";

    /// <summary>400 - a query parameter has an unsupported value.</summary>
    public const string QueryValueInvalid = "ASSET_QUERY_VALUE_INVALID";

    /// <summary>400 - the cursor cannot be used; read the list again from the first page.</summary>
    public const string CursorInvalid = "ASSET_CURSOR_INVALID";

    /// <summary>400 - the disposal date of an asset would be before its purchase date.</summary>
    public const string DisposalBeforePurchase = "ASSET_DISPOSAL_BEFORE_PURCHASE";

    /// <summary>409 - the asset is already disposed.</summary>
    public const string AlreadyDisposed = "ASSET_ALREADY_DISPOSED";

    /// <summary>409 - the asset to restore is not disposed.</summary>
    public const string NotDisposed = "ASSET_NOT_DISPOSED";

    /// <summary>428 - a change was sent without the <c>If-Match</c> header.</summary>
    public const string VersionRequired = "ASSET_VERSION_REQUIRED";

    /// <summary>400 - the <c>If-Match</c> header does not hold one version.</summary>
    public const string VersionInvalid = "ASSET_VERSION_INVALID";

    /// <summary>412 - the asset changed after the version in <c>If-Match</c> was read.</summary>
    public const string VersionStale = "ASSET_VERSION_STALE";
}
