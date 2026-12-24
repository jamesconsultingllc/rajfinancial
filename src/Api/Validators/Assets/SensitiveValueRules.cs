using System.Text.RegularExpressions;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Format checks for protected asset values.
/// </summary>
internal static partial class SensitiveValueRules
{
    /// <summary>Maximum length of an account or policy number.</summary>
    public const int AccountNumberMaxLength = 100;

    // The characters masked values are drawn with. A value that contains one is a masked value sent back.
    private const string MASK_CHARACTERS = "•●∙·*";

    private const int ABA_MODULUS = 10;

    // The ABA checksum weights, repeated for each group of three digits.
    private static readonly int[] AbaWeights = [3, 7, 1];

    /// <summary>Whether the value contains a character used for masking.</summary>
    public static bool IsMasked(string? value) => value is not null && value.AsSpan().ContainsAny(MASK_CHARACTERS);

    /// <summary>Whether the value is an account or policy number of an accepted length.</summary>
    public static bool IsAccountNumber(string? value) => value is { Length: <= AccountNumberMaxLength };

    /// <summary>Whether the value has nine digits and a valid ABA checksum.</summary>
    public static bool IsRoutingNumber(string? value) =>
        value is not null
        && NineDigits().IsMatch(value)
        && value.Select((digit, index) => (digit - '0') * AbaWeights[index % AbaWeights.Length]).Sum() % ABA_MODULUS == 0;

    /// <summary>Whether the value has the form XX-XXXXXXX, with or without the hyphen.</summary>
    public static bool IsEin(string? value) => value is not null && Ein().IsMatch(value);

    /// <summary>Whether the value has 17 letters and digits without I, O and Q.</summary>
    public static bool IsVin(string? value) => value is not null && Vin().IsMatch(value);

    [GeneratedRegex(@"\A[0-9]{9}\z")]
    private static partial Regex NineDigits();

    [GeneratedRegex(@"\A[0-9]{2}-?[0-9]{7}\z")]
    private static partial Regex Ein();

    [GeneratedRegex(@"\A[A-HJ-NPR-Za-hj-npr-z0-9]{17}\z")]
    private static partial Regex Vin();
}
