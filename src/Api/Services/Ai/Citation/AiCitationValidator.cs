using System.Globalization;
using System.Text.RegularExpressions;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Citation;

/// <summary>
/// Pure numeric-coverage validator for <see cref="AiAnsweredQuestion"/> (B2 AC1, AB#649).
/// </summary>
/// <remarks>
/// <para>
/// <b>Policy v1.</b> Every numeric token in <see cref="AiAnsweredQuestion.Answer"/>
/// must be present (within tolerance) as <see cref="AiCitation.Value"/> in
/// <see cref="AiAnsweredQuestion.Citations"/>. Token canonicalization handles US-locale
/// currency/thousands/percent/scale-suffix shorthand (<c>$1,234.56</c>, <c>12.5%</c>,
/// <c>3M</c>). Tokens classified as date-like, ordinal, enumeration markers, or
/// alphanumeric identifiers are exempt.
/// </para>
/// <para>
/// <b>Known limitations (v1).</b> ASCII / US-locale only; no spelled-out numerals
/// ("twelve thousand"); no fractions ("1/2"); no scientific notation; no Unicode
/// minus or non-breaking space; no localized formats; <b>no range syntax</b>
/// ("$1–2M" / "1-2k" tokenize as separate endpoints — only the second endpoint
/// receives the scale suffix; both must be cited individually). Test sets
/// prefixed <c>KnownFalsePositive_</c> / <c>KnownFalseNegative_</c> document the
/// boundary; DO NOT "fix" them without expanding the policy. Linked to plan.md
/// PR-A3 v4 numeric policy v1.
/// </para>
/// <para>
/// <b>PII guard.</b> <see cref="ValidationFailure"/> exposes only enum-shaped
/// metadata (<see cref="FailureKind"/>, <see cref="TokenCategory"/>,
/// <see cref="TokenLengthBucket"/>, low-cardinality <see cref="ValidationFailure.ReasonCode"/>).
/// Raw token text, the answer body, and the question are NEVER surfaced — the
/// architecture test in <c>AiSafetyArchitectureTests</c> enforces the logger
/// template allowlist on EventId 8101.
/// </para>
/// </remarks>
internal static class AiCitationValidator
{
    private const decimal AbsoluteTolerance = 0.005m;
    private const decimal RelativeEpsilon = 0.000001m;

    // Numeric token: optional sign, digits with optional grouping, optional decimal,
    // optional percent, optional scale suffix. Currency symbol stripped before match.
    private static readonly Regex NumericTokenPattern = new(
        @"-?\d{1,3}(?:,\d{3})+(?:\.\d+)?|-?\d+(?:\.\d+)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IsoDatePattern = new(
        @"\b\d{4}-\d{2}-\d{2}(?:[T ]\d{2}:\d{2}(?::\d{2})?)?\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IdentifierPattern = new(
        @"\b[A-Za-z][A-Za-z0-9]*\d+[A-Za-z0-9]*\b|\b[A-Za-z]+[0-9]+\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // US retirement-plan identifiers like 401k, 401(k), 403b, 403(b), 457b,
    // 457(b), 529 — digit-leading so IdentifierPattern misses them. Without
    // this, "Your 401(k) balance is $100" would canonicalize "401" via the
    // 'k' scale-suffix as 401,000 and demand a citation. Stripped BEFORE
    // numeric tokenization runs.
    // Letter portion is constrained to the documented set: 401k, 403b, 457b.
    // A bare [a-z] would also match e.g. "401a"/"401q" and silently exempt
    // numerics that should still require citations.
    //
    // Round-6: trailing `\b` on each branch so the exemption doesn't fire as a
    // prefix inside longer identifiers (e.g. `401kPlan` would have eaten the
    // 401 segment without a trailing boundary). The bare `\b529\b` branch was
    // also too eager — it would strip `$529` or a count of `529 widgets` and
    // silently bypass citation enforcement. We now require the literal 529 to
    // be followed by a retirement-plan context word (`plan` / `account` /
    // `college`, optional possessive 's), and we forbid an immediately
    // preceding currency symbol so `$529` still tokenizes as currency.
    private static readonly Regex RetirementPlanPattern = new(
        @"\b401\s*\(?k\)?\b|\b(?:403|457)\s*\(?b\)?\b|(?<![\$€£])(?<![\$€£]\s)\b529\b(?=\s+(?:plan|account|college)\b)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // Ordinals (1st, 2nd) and enumeration markers ((1), 1. at line start).
    private static readonly Regex OrdinalPattern = new(
        @"\b\d+(?:st|nd|rd|th)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex EnumerationPattern = new(
        @"(?:^|\s)\(?\d+\)\.?(?=\s)|(?:^|\n)\s*\d+\.\s",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Known v1 gap: bare 4-digit years (e.g., "in 2024 the rate was…") that are
    // NOT preceded/followed by a month name fall through IsoDatePattern and are
    // treated as numeric tokens requiring citation. See KnownFalsePositive_*
    // tests in AiCitationValidatorTests. Expanding this requires a broader
    // date-aware lexer; deferred to the v2 numeric policy.

    public static ValidationResult Validate(AiAnsweredQuestion response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (string.IsNullOrWhiteSpace(response.Answer))
        {
            return ValidationResult.Success;
        }

        var sanitized = StripExemptSpans(response.Answer);
        var citations = response.Citations;

        foreach (Match match in NumericTokenPattern.Matches(sanitized))
        {
            if (!TryCanonicalize(sanitized, match, out var parsed, out var category))
            {
                continue;
            }

            if (!HasMatchingCitation(parsed, category, citations))
            {
                return ValidationResult.Reject(new ValidationFailure(
                    FailureKind.UncitedNumeric,
                    ReasonCode: "answer_numeric_not_in_citations",
                    Category: category,
                    LengthBucket: BucketOf(match.Length)));
            }
        }

        return ValidationResult.Success;
    }

    public static ValidationResult MalformedJson(string reasonCode)
        => ValidationResult.Reject(new ValidationFailure(
            FailureKind.MalformedJson,
            ReasonCode: reasonCode,
            Category: TokenCategory.Unknown,
            LengthBucket: TokenLengthBucket.Tiny));

    public static ValidationResult SchemaMismatch(string reasonCode)
        => ValidationResult.Reject(new ValidationFailure(
            FailureKind.SchemaMismatch,
            ReasonCode: reasonCode,
            Category: TokenCategory.Unknown,
            LengthBucket: TokenLengthBucket.Tiny));

    private static string StripExemptSpans(string text)
    {
        var stripped = IsoDatePattern.Replace(text, " ");
        stripped = OrdinalPattern.Replace(stripped, " ");
        stripped = EnumerationPattern.Replace(stripped, " ");
        stripped = RetirementPlanPattern.Replace(stripped, " ");
        stripped = IdentifierPattern.Replace(stripped, " ");
        return stripped;
    }

    private static bool TryCanonicalize(
        string source,
        Match match,
        out decimal value,
        out TokenCategory category)
    {
        var raw = match.Value;
        var preceding = match.Index > 0 ? source[match.Index - 1] : ' ';
        var following = match.Index + match.Length < source.Length
            ? source[match.Index + match.Length]
            : ' ';

        var stripped = raw.Replace(",", string.Empty, StringComparison.Ordinal);
        var multiplier = ResolveScaleMultiplier(following, out var scaleSetsDecimal);
        category = ClassifyCategory(raw, preceding, following, scaleSetsDecimal);

        // Detect a negative-currency form like "-$100" / "-€50". The numeric
        // regex doesn't capture the leading '-', so without this we'd canonicalize
        // "-$100" as +100 and accept it against a citation of $100 (or vice
        // versa). Sign detection is gated on a currency symbol immediately
        // before the digit so we don't accidentally negate range/enumeration
        // forms like "5-10" where '-' is a separator, not a sign.
        var isNegativeCurrency =
            category == TokenCategory.Currency
            && match.Index >= 2
            && source[match.Index - 2] == '-';

        if (!decimal.TryParse(stripped, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            value = 0m;
            category = TokenCategory.Unknown;
            return false;
        }

        if (isNegativeCurrency)
        {
            parsed = -parsed;
        }

        value = parsed * multiplier;
        return true;
    }

    private static decimal ResolveScaleMultiplier(char following, out bool scaleSetsDecimal)
    {
        scaleSetsDecimal = true;
        return following switch
        {
            'K' or 'k' => 1_000m,
            'M' or 'm' => 1_000_000m,
            'B' or 'b' => 1_000_000_000m,
            'T' or 't' => 1_000_000_000_000m,
            _ => SetFalse(out scaleSetsDecimal),
        };

        static decimal SetFalse(out bool flag)
        {
            flag = false;
            return 1m;
        }
    }

    private static TokenCategory ClassifyCategory(string raw, char preceding, char following, bool scaleSetsDecimal)
    {
        if (preceding is '$' or '€' or '£')
        {
            return TokenCategory.Currency;
        }
        if (following == '%')
        {
            return TokenCategory.Percent;
        }
        if (scaleSetsDecimal || raw.Contains('.', StringComparison.Ordinal))
        {
            return TokenCategory.Decimal;
        }
        return TokenCategory.Integer;
    }

    private static bool HasMatchingCitation(decimal candidate, TokenCategory category, IReadOnlyList<AiCitation> citations)
    {
        // Round-8: enforce unit-class compatibility so an answer of "22%"
        // can't be silently satisfied by a citation of "$22" (or vice versa).
        // Plain Integer / Decimal / Unknown tokens fall back to unit-less
        // matching (no metadata to compare); Currency and Percent tokens
        // require the citation's metadata to agree.
        foreach (var cited in citations)
        {
            if (!IsCategoryCompatible(category, cited))
            {
                continue;
            }

            var diff = Math.Abs(candidate - cited.Value);
            var relative = Math.Abs(candidate) * RelativeEpsilon;
            var tolerance = AbsoluteTolerance > relative ? AbsoluteTolerance : relative;
            if (diff <= tolerance)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCategoryCompatible(TokenCategory category, AiCitation citation) => category switch
    {
        TokenCategory.Currency => !string.IsNullOrEmpty(citation.CurrencyCode),
        TokenCategory.Percent => citation.Unit == "%",
        // Integers, Decimals, Unknown: unit-less — accept any citation.
        _ => true,
    };

    private static TokenLengthBucket BucketOf(int length) => length switch
    {
        <= 2 => TokenLengthBucket.Tiny,
        <= 4 => TokenLengthBucket.Short,
        <= 8 => TokenLengthBucket.Medium,
        _ => TokenLengthBucket.Long,
    };
}

internal enum FailureKind
{
    Unknown = 0,
    MalformedJson,
    SchemaMismatch,
    UncitedNumeric,
}

internal enum TokenCategory
{
    Unknown = 0,
    Integer,
    Decimal,
    Currency,
    Percent,
    DateLike,
    IdentifierLike,
}

internal enum TokenLengthBucket
{
    Tiny = 0,
    Short,
    Medium,
    Long,
}

internal sealed record ValidationFailure(
    FailureKind Kind,
    string ReasonCode,
    TokenCategory Category,
    TokenLengthBucket LengthBucket);

internal sealed record ValidationResult(bool IsValid, ValidationFailure? Failure)
{
    public static readonly ValidationResult Success = new(true, null);

    public static ValidationResult Reject(ValidationFailure failure) => new(false, failure);
}
