using FluentValidation;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Reusable rules for per-type asset metadata. Every number is bounded, which also rejects NaN and
///     infinity, and every text and list is capped, so any accepted metadata can be stored as JSON.
///     Messages name the field and the limit, never the submitted value.
/// </summary>
internal static class MetadataRules
{
    /// <summary>Maximum length of codes, symbols and serial numbers.</summary>
    public const int CodeMaxLength = 100;

    /// <summary>Maximum length of names and labels.</summary>
    public const int NameMaxLength = 200;

    /// <summary>Maximum length of longer descriptive text.</summary>
    public const int TextMaxLength = 1000;

    /// <summary>Largest accepted amount, price or quantity.</summary>
    public const double MaxAmount = 1_000_000_000_000_000d;

    /// <summary>Largest accepted whole-number count.</summary>
    public const int MaxCount = 1_000_000_000;

    /// <summary>Largest accepted ordinary percentage.</summary>
    public const double MaxPercent = 100d;

    /// <summary>Largest accepted yield or match percentage, which can exceed 100.</summary>
    public const double MaxRate = 100_000d;

    /// <summary>Largest accepted length of a term or schedule in months.</summary>
    public const int MaxMonths = 1200;

    private const string AMOUNT_MESSAGE = "{PropertyName} must not exceed 1,000,000,000,000,000";
    private const string DATE_MESSAGE = "{PropertyName} must be a date from 1000-01-01 to 9998-12-31";

    // The margin at both ends leaves room for any time zone offset.
    private static readonly DateTime MinDate = new(1000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MaxDate = new(9998, 12, 31, 23, 59, 59, DateTimeKind.Utc);

    private const int MIN_YEAR = 1000;
    private const int MAX_YEAR = 9999;

    /// <summary>Requires non-blank text of at most <paramref name="maxLength"/> characters.</summary>
    public static IRuleBuilderOptions<T, string?> RequiredText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule
            .NotEmpty()
            .WithErrorCode(AssetErrorCodes.MetadataFieldRequired)
            .WithMessage("{PropertyName} is required")
            .OptionalText(maxLength);

    /// <summary>Caps text at <paramref name="maxLength"/> characters when it is present.</summary>
    public static IRuleBuilderOptions<T, string?> OptionalText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule
            .MaximumLength(maxLength)
            .WithErrorCode(AssetErrorCodes.MetadataFieldMaxLength)
            .WithMessage("{PropertyName} must not exceed {MaxLength} characters");

    /// <summary>Requires text, when present, to match <paramref name="pattern"/>.</summary>
    public static IRuleBuilderOptions<T, string?> Format<T>(
        this IRuleBuilder<T, string?> rule, string pattern, string description) =>
        rule
            .Matches(pattern)
            .WithErrorCode(AssetErrorCodes.MetadataFieldInvalid)
            .WithMessage($"{{PropertyName}} must be {description}");

    /// <summary>Requires a defined enum value.</summary>
    public static IRuleBuilderOptions<T, TEnum> KnownValue<T, TEnum>(this IRuleBuilder<T, TEnum> rule) =>
        rule
            .IsInEnum()
            .WithErrorCode(AssetErrorCodes.MetadataFieldInvalid)
            .WithMessage("{PropertyName} is not a known value");

    /// <summary>Requires a finite number from zero to <paramref name="max"/>.</summary>
    public static IRuleBuilderOptions<T, double> UpTo<T>(this IRuleBuilder<T, double> rule, double max) =>
        rule.InclusiveBetween(0d, max).OutOfRange();

    /// <inheritdoc cref="UpTo{T}(IRuleBuilder{T, double}, double)"/>
    public static IRuleBuilderOptions<T, double?> UpTo<T>(this IRuleBuilder<T, double?> rule, double max) =>
        rule.InclusiveBetween(0d, max).OutOfRange();

    /// <summary>Requires a whole number from zero to <paramref name="max"/>.</summary>
    public static IRuleBuilderOptions<T, int?> UpTo<T>(this IRuleBuilder<T, int?> rule, int max) =>
        rule.InclusiveBetween(0, max).OutOfRange();

    /// <summary>Requires a 4-digit year.</summary>
    public static IRuleBuilderOptions<T, int> FourDigitYear<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(MIN_YEAR, MAX_YEAR).OutOfRange();

    /// <inheritdoc cref="FourDigitYear{T}(IRuleBuilder{T, int})"/>
    public static IRuleBuilderOptions<T, int?> FourDigitYear<T>(this IRuleBuilder<T, int?> rule) =>
        rule.InclusiveBetween(MIN_YEAR, MAX_YEAR).OutOfRange();

    /// <summary>Requires an amount of the asset itself to fit its decimal(18,2) column.</summary>
    public static IRuleBuilderOptions<T, double> StorableAmount<T>(this IRuleBuilder<T, double> rule) =>
        rule.LessThanOrEqualTo(MaxAmount).WithErrorCode(AssetErrorCodes.AmountOutOfRange).WithMessage(AMOUNT_MESSAGE);

    /// <inheritdoc cref="StorableAmount{T}(IRuleBuilder{T, double})"/>
    public static IRuleBuilderOptions<T, double?> StorableAmount<T>(this IRuleBuilder<T, double?> rule) =>
        rule.LessThanOrEqualTo(MaxAmount).WithErrorCode(AssetErrorCodes.AmountOutOfRange).WithMessage(AMOUNT_MESSAGE);

    /// <summary>
    ///     Requires a date, when present, that can be stored and read back. A binary request can carry
    ///     any 64-bit value as a date, so the check compares ticks and never formats the value.
    /// </summary>
    public static IRuleBuilderOptions<T, DateTime?> StorableDate<T>(
        this IRuleBuilder<T, DateTime?> rule, string errorCode = AssetErrorCodes.MetadataFieldOutOfRange) =>
        rule.Must(date => date is null || IsStorable(date.Value)).WithErrorCode(errorCode).WithMessage(DATE_MESSAGE);

    /// <inheritdoc cref="StorableDate{T}(IRuleBuilder{T, DateTime?}, string)"/>
    public static IRuleBuilderOptions<T, DateTime> StorableDate<T>(this IRuleBuilder<T, DateTime> rule) =>
        rule.Must(IsStorable).WithErrorCode(AssetErrorCodes.MetadataFieldOutOfRange).WithMessage(DATE_MESSAGE);

    /// <summary>Requires a value to be present.</summary>
    public static IRuleBuilderOptions<T, TProperty> Required<T, TProperty>(this IRuleBuilder<T, TProperty> rule) =>
        rule
            .NotNull()
            .WithErrorCode(AssetErrorCodes.MetadataFieldRequired)
            .WithMessage("{PropertyName} is required");

    /// <summary>Caps the number of entries in a list.</summary>
    public static IRuleBuilderOptions<T, TItem[]?> MaxItems<T, TItem>(this IRuleBuilder<T, TItem[]?> rule, int max) =>
        rule
            .Must(items => items is null || items.Length <= max)
            .WithErrorCode(AssetErrorCodes.MetadataTooManyItems)
            .WithMessage($"{{PropertyName}} must not have more than {max} entries");

    /// <summary>Applies the out-of-range error code and message to the preceding rule.</summary>
    public static IRuleBuilderOptions<T, TProperty> OutOfRange<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule) =>
        rule
            .WithErrorCode(AssetErrorCodes.MetadataFieldOutOfRange)
            .WithMessage("{PropertyName} must be between {From} and {To}");

    private static bool IsStorable(DateTime date) => date.Ticks >= MinDate.Ticks && date.Ticks <= MaxDate.Ticks;
}
