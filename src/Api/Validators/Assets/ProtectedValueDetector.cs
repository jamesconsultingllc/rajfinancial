using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Recognizes free-text names and values that look like a protected asset value.
/// </summary>
/// <remarks>
///     This is a guard against mistakes, not a guarantee: a value under an unrelated name, or written
///     inside a longer text, is not recognized.
/// </remarks>
internal static partial class ProtectedValueDetector
{
    private const string USE_ACCOUNT_NUMBER = "Send an account or policy number in sensitive.accountNumber";
    private const string USE_ROUTING_NUMBER = "Send a routing number in sensitive.routingNumber";
    private const string USE_EIN = "Send an employer or tax identification number in sensitive.ein";
    private const string USE_VIN = "Send a vehicle identification number in sensitive.vin";
    private const string NOT_STORED = "Social Security numbers cannot be stored in an asset";

    private const int ABA_PREFIX_LENGTH = 2;

    /// <summary>
    ///     Says what to do instead when <paramref name="name"/> names a protected value; otherwise null.
    /// </summary>
    public static string? AdviceForName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        // "vinNumber" is read as two words, and "VINs" as one, so both readings are checked.
        var text = Normalize(name);
        return AdviceForWords(ToWords(text)) ?? AdviceForWords(ToWords(CaseBoundary().Replace(text, " ")));
    }

    /// <summary>
    ///     Says what to do instead when the whole <paramref name="value"/> is a routing number, an EIN or
    ///     a VIN; otherwise null. Only strong matches count, so ordinary numbers are accepted.
    /// </summary>
    public static string? AdviceForValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = Normalize(value).Trim();
        if (SensitiveValueRules.IsRoutingNumber(text) && HasAssignedAbaPrefix(text))
            return USE_ROUTING_NUMBER;

        // Without its hyphen an EIN is any nine digits, and a VIN mixes letters and digits.
        if (text.Contains('-') && SensitiveValueRules.IsEin(text))
            return USE_EIN;

        return SensitiveValueRules.IsVin(text) && text.Any(char.IsAsciiLetter) && text.Any(char.IsAsciiDigit)
            ? USE_VIN
            : null;
    }

    private static string? AdviceForWords(string words)
    {
        if (RoutingName().IsMatch(words))
            return USE_ROUTING_NUMBER;

        if (AccountName().IsMatch(words))
            return USE_ACCOUNT_NUMBER;

        if (EinName().IsMatch(words))
            return USE_EIN;

        if (VinName().IsMatch(words))
            return USE_VIN;

        return SocialSecurityName().IsMatch(words) ? NOT_STORED : null;
    }

    /// <summary>Applies NFKC and drops invisible format characters. Invalid Unicode is replaced first.</summary>
    private static string Normalize(string text) =>
        string.Concat(text.EnumerateRunes().Where(rune => Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format))
            .Normalize(NormalizationForm.FormKC);

    /// <summary>Lower-case words of letters, one space apart. Spelled-out letters such as v.i.n. are joined.</summary>
    private static string ToWords(string text)
    {
        var words = NonLetters().Replace(text, " ").Trim().ToLowerInvariant();
        return SpelledOut().Replace(words, string.Empty);
    }

    // The first two digits of an assigned number: Federal Reserve districts, thrifts, electronic and checks.
    private static bool HasAssignedAbaPrefix(string digits) =>
        int.Parse(digits.AsSpan(0, ABA_PREFIX_LENGTH), CultureInfo.InvariantCulture)
            is <= 12 or (>= 21 and <= 32) or (>= 61 and <= 72) or 80;

    [GeneratedRegex(@"(?<=\p{Ll})(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll})")]
    private static partial Regex CaseBoundary();

    [GeneratedRegex(@"\P{L}+")]
    private static partial Regex NonLetters();

    [GeneratedRegex(@"(?<=\b\p{L}) (?=\p{L}\b)")]
    private static partial Regex SpelledOut();

    // Long tokens match inside a word; short ones only as a word, so vintage, protein and cabana pass.
    [GeneratedRegex(@"routing|\baba(?:number|num|no)?\b")]
    private static partial Regex RoutingName();

    [GeneratedRegex(@"account(?!ant|ing|ab)|acct|policy|\biban(?:number|num|no)?\b")]
    private static partial Regex AccountName();

    [GeneratedRegex(@"\beins?(?:number|num|no)?\b|\btax ?ids?(?:number|num|no)?\b|\btax(?:payer)? ?identification|employer ?identification")]
    private static partial Regex EinName();

    [GeneratedRegex(@"\bvins?(?:number|num|no)?\b|vehicle ?identification")]
    private static partial Regex VinName();

    [GeneratedRegex(@"\bssns?(?:number|num|no)?\b|social ?security")]
    private static partial Regex SocialSecurityName();
}
