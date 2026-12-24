using System.Globalization;
using System.Text.RegularExpressions;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Recognizes free-text names and values that look like a protected asset value.
/// </summary>
/// <remarks>
///     This is a guard against mistakes, not a guarantee: an account number has no fixed form, so
///     its value is only recognized by the name of its field.
/// </remarks>
internal static partial class ProtectedValueDetector
{
    /// <summary>Where an account or policy number belongs.</summary>
    public const string UseAccountNumber = "Send an account or policy number in sensitive.accountNumber";

    /// <summary>Where a routing number belongs.</summary>
    public const string UseRoutingNumber = "Send a routing number in sensitive.routingNumber";

    /// <summary>Where an EIN belongs.</summary>
    public const string UseEin = "Send an employer or tax identification number in sensitive.ein";

    /// <summary>Where a VIN belongs.</summary>
    public const string UseVin = "Send a vehicle identification number in sensitive.vin";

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
        var text = SensitiveValueRules.Normalize(name);
        return AdviceForWords(ToWords(text)) ?? AdviceForWords(ToWords(CaseBoundary().Replace(text, " ")));
    }

    /// <summary>
    ///     Says what to do instead when <paramref name="text"/> contains a routing number, an EIN, a VIN or
    ///     a Social Security number; otherwise null. Only a checksum or an exact form counts, so ordinary
    ///     numbers are accepted.
    /// </summary>
    public static string? AdviceForValue(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var value = Dash().Replace(Whitespace().Replace(SensitiveValueRules.Normalize(text), " "), "-");
        if (HyphenatedSocialSecurityNumber().IsMatch(value))
            return NOT_STORED;

        if (HyphenatedEin().IsMatch(value))
            return UseEin;

        if (SeventeenCharacters().Matches(value).Any(match => IsMixedVin(match.Value)))
            return UseVin;

        var nineDigits = NineDigits().Matches(value).Concat(NineSpacedDigits().Matches(value))
            .Select(match => match.Value.Replace(" ", string.Empty, StringComparison.Ordinal))
            .ToList();
        if (nineDigits.Any(digits => SensitiveValueRules.IsRoutingNumber(digits) && HasAssignedAbaPrefix(digits)))
            return UseRoutingNumber;

        // Without its hyphens an EIN or a Social Security number is any nine digits, unless the text names it.
        return nineDigits.Count > 0 && AdviceForName(value) is UseEin or NOT_STORED ? AdviceForName(value) : null;
    }

    private static string? AdviceForWords(string words)
    {
        if (RoutingName().IsMatch(words))
            return UseRoutingNumber;

        if (AccountName().IsMatch(words))
            return UseAccountNumber;

        if (EinName().IsMatch(words))
            return UseEin;

        if (VinName().IsMatch(words))
            return UseVin;

        return SocialSecurityName().IsMatch(words) ? NOT_STORED : null;
    }

    /// <summary>Lower-case words of letters, one space apart. Spelled-out letters such as v.i.n. are joined.</summary>
    private static string ToWords(string text)
    {
        var words = NonLetters().Replace(text, " ").Trim().ToLowerInvariant();
        return SpelledOut().Replace(words, string.Empty);
    }

    private static bool IsMixedVin(string text) =>
        SensitiveValueRules.IsVin(text) && text.Any(char.IsAsciiLetter) && text.Any(char.IsAsciiDigit);

    // The first two digits of an assigned number: Federal Reserve districts, thrifts, electronic and checks.
    private static bool HasAssignedAbaPrefix(string digits) =>
        int.Parse(digits.AsSpan(0, ABA_PREFIX_LENGTH), CultureInfo.InvariantCulture)
            is <= 12 or (>= 21 and <= 32) or (>= 61 and <= 72) or 80;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\p{Pd}")]
    private static partial Regex Dash();

    // A match stands alone: it is not part of a longer word, number, amount, date or part number.
    [GeneratedRegex(@"(?<![\p{L}\p{N}]|[\p{L}\p{N}][.,/-])[0-9]{9}(?![\p{L}\p{N}]|[.,/-][\p{L}\p{N}])")]
    private static partial Regex NineDigits();

    [GeneratedRegex(@"(?<![\p{L}\p{N}]|\p{N}[ .,/-])[0-9](?: ?[0-9]){8}(?![\p{L}\p{N}]|[ .,/-]\p{N})")]
    private static partial Regex NineSpacedDigits();

    [GeneratedRegex(@"(?<![\p{L}\p{N}]|[\p{L}\p{N}][.,/-])[0-9]{2} ?- ?[0-9]{7}(?![\p{L}\p{N}]|[.,/-][\p{L}\p{N}])")]
    private static partial Regex HyphenatedEin();

    [GeneratedRegex(@"(?<![\p{L}\p{N}]|[\p{L}\p{N}][.,/-])[0-9]{3} ?- ?[0-9]{2} ?- ?[0-9]{4}(?![\p{L}\p{N}]|[.,/-][\p{L}\p{N}])")]
    private static partial Regex HyphenatedSocialSecurityNumber();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])[A-Za-z0-9]{17}(?![\p{L}\p{N}])")]
    private static partial Regex SeventeenCharacters();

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
