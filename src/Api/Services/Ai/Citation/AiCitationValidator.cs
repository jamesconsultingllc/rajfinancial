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
/// minus; no localized formats; <b>no range syntax</b>
/// ("$1–2M" / "1-2k" tokenize as separate endpoints — only the second endpoint
/// receives the scale suffix; both must be cited individually. Round-9:
/// currency context now propagates across the range so the second endpoint
/// inherits the leading $/€/£ for unit-compatibility, but each endpoint is
/// still validated as its own token). Round-10/16/17: NBSP and arbitrary
/// whitespace runs (tabs, multi-space, NBSP) ARE supported between a currency
/// symbol and the digits it qualifies (\$\u00a01,234, \$\t1-2M) via
/// <c>HasImmediateCurrencyPrefix</c> + <c>CurrencyRangePrefixPattern</c>'s
/// <c>\s*</c> tolerance. Test sets prefixed <c>KnownFalsePositive_</c> /
/// <c>KnownFalseNegative_</c> document the boundary; DO NOT "fix" them without
/// expanding the policy. Linked to plan.md PR-A3 v4 numeric policy v1.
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

    // Numeric token: optional sign, digits with optional grouping, optional
    // decimal. Currency symbols, scale suffixes (k/m/b/t), and percent (`%`)
    // are NOT in this pattern — they're inferred from the surrounding context
    // (preceding char $/€/£ + currency-range scan and trailing-char scan in
    // ResolveScaleMultiplier / ClassifyCategory) in TryCanonicalize.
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
    // `college`, optional possessive 's), and the currency-prefix guard runs
    // as a programmatic backward-scan in StripExemptSpans (round-10) so it
    // catches multi-whitespace and tab variants like `$  529 plan` and
    // `$\t529 plan` that fixed-width regex lookbehinds could not.
    private static readonly Regex RetirementPlanPattern = new(
        @"\b401\s*\(?k\)?\b|\b(?:403|457)\s*\(?b\)?\b|\b529\b(?=\s+(?:plan|account|college)\b)",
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
        // Round-10: replace the fixed-width `(?<![$€£])(?<![$€£]\s)` lookbehinds
        // on the 529 branch with a programmatic guard that walks back over
        // ANY run of whitespace (including tabs) before checking for a
        // currency symbol. The previous lookbehinds only handled 0 or 1
        // preceding whitespace char, so `$  529 plan` (two spaces) and
        // `$\t529 plan` would silently slip through and exempt the 529 from
        // citation enforcement. The match evaluator returns the original
        // matched text (preserving the token for the numeric pass) when a
        // currency-prefix is detected, and the exemption sentinel space
        // otherwise.
        stripped = RetirementPlanPattern.Replace(stripped, match =>
        {
            // Only the 529 branch needs the runtime guard — 401k/403b/457b
            // are digit-leading-but-letter-anchored and never collide with
            // currency. Detect the 529 branch by its first three chars.
            if (match.Length >= 3
                && match.Value[0] == '5'
                && match.Value[1] == '2'
                && match.Value[2] == '9'
                && HasImmediateCurrencyPrefix(stripped, match.Index))
            {
                // Currency-prefixed — do NOT strip; let the numeric pass
                // tokenize 529 as a regular currency value requiring a
                // citation.
                return match.Value;
            }
            return " ";
        });
        stripped = IdentifierPattern.Replace(stripped, " ");
        return stripped;
    }

    /// <summary>
    /// Round-10: walk backwards from <paramref name="index"/> over ASCII +
    /// Unicode whitespace (spaces, tabs, NBSP, etc.) and return <c>true</c>
    /// if the first non-whitespace character is a currency symbol
    /// (<c>$</c>/<c>€</c>/<c>£</c>). Replaces the earlier fixed-width regex
    /// lookbehinds that only handled 0 or 1 preceding whitespace char.
    /// </summary>
    private static bool HasImmediateCurrencyPrefix(string source, int index)
    {
        var i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(source[i]))
        {
            i--;
        }
        if (i < 0)
        {
            return false;
        }
        return source[i] is '$' or '€' or '£';
    }

    /// <summary>
    /// Round-21: returns <c>true</c> when the digit at <paramref name="index"/>
    /// is part of a negative-currency form (<c>-$100</c>, <c>-$ 100</c>,
    /// <c>-$\t100</c>, <c>-€\u00a050</c>). Walks back over any whitespace
    /// run to the currency symbol, then checks for a leading <c>-</c>
    /// immediately before the symbol. Whitespace tolerance mirrors
    /// <see cref="HasImmediateCurrencyPrefix"/> so the negative-form gate
    /// stays consistent with the currency-context detector.
    /// </summary>
    private static bool HasNegativeCurrencyPrefix(string source, int index)
    {
        var i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(source[i]))
        {
            i--;
        }
        if (i < 0 || source[i] is not ('$' or '€' or '£'))
        {
            return false;
        }
        return i >= 1 && source[i - 1] == '-';
    }

    /// <summary>
    /// Returns <c>true</c> when the leading <c>-</c> that <see cref="NumericTokenPattern"/>
    /// greedily consumed for the current match is actually a range separator,
    /// not a real numeric sign. Round-11 widened the criterion: in addition to
    /// the round-9 currency-context case (e.g. <c>$1-2M</c>), a hyphen sitting
    /// directly between two digits (e.g. <c>1-2M widgets</c>) is also treated
    /// as a separator. The pre-digit currency-symbol check still excludes
    /// real negative-currency forms like <c>-$100</c>, which are handled by
    /// the dedicated negative-currency detection in <see cref="TryCanonicalize"/>.
    /// </summary>
    private static bool IsConsumedHyphenRangeSeparator(
        string source,
        int matchIndex,
        bool rawStartsWithMinus,
        char preceding,
        bool hasCurrencyContext)
    {
        if (!rawStartsWithMinus)
        {
            return false;
        }
        if (preceding is '$' or '€' or '£')
        {
            return false;
        }
        if (hasCurrencyContext)
        {
            return true;
        }
        // Digit-hyphen-digit fallback: the hyphen at matchIndex is preceded
        // by another digit, meaning we're between two numerals.
        return matchIndex >= 1 && char.IsDigit(source[matchIndex - 1]);
    }

    private static bool TryCanonicalize(
        string source,
        Match match,
        out decimal value,
        out TokenCategory category)
    {
        var raw = match.Value;
        // Round-9: when the numeric regex's optional `-?` greedily consumed a
        // range-separator hyphen (e.g. "$1-2M" tokenizes as `1` then `-2`),
        // we must look up currency context from the DIGIT position, not the
        // sign position, and strip the consumed `-` from the value so it
        // isn't interpreted as negation. The negative-currency detector
        // below still handles real negative forms like "-$100".
        var rawStartsWithMinus = raw.Length > 0 && raw[0] == '-';
        var digitIndex = rawStartsWithMinus ? match.Index + 1 : match.Index;
        var preceding = digitIndex > 0 ? source[digitIndex - 1] : ' ';
        var following = match.Index + match.Length < source.Length
            ? source[match.Index + match.Length]
            : ' ';

        var stripped = raw.Replace(",", string.Empty, StringComparison.Ordinal);
        var multiplier = ResolveScaleMultiplier(following, out var scaleSetsDecimal);
        // Round-16: previously only the character immediately before the
        // digit was checked for a currency symbol, so amounts written with
        // ANY whitespace after the symbol (`$ 529`, `$\t529`, `$\u00a0529`,
        // `$  1,234.56`) were misclassified as Integer/Decimal and could
        // be satisfied by a citation with no `CurrencyCode` — a unit-
        // compatibility hole in `IsCategoryCompatible`. Reuse the same
        // whitespace-tolerant scan we already use for the 529-exemption
        // currency-prefix guard so currency-context detection is consistent
        // across both call sites.
        var hasCurrencyContext = HasImmediateCurrencyPrefix(source, digitIndex)
            || HasCurrencyRangeContext(source, digitIndex);
        category = ClassifyCategory(raw, hasCurrencyContext, following, scaleSetsDecimal);

        // If the leading `-` was actually a range separator, drop it before
        // parsing so the endpoint canonicalizes to its positive value.
        // Round-11: widened from "currency context only" to also fire when
        // the hyphen sits directly between two numerals — see
        // <see cref="IsConsumedHyphenRangeSeparator"/>.
        if (IsConsumedHyphenRangeSeparator(source, match.Index, rawStartsWithMinus, preceding, hasCurrencyContext))
        {
            stripped = stripped.Substring(1);
        }

        // Detect a negative-currency form like "-$100" / "-€50" / "-$ 100".
        // Round-21: previously this required the '-' to be exactly two chars
        // before the digit, which broke when whitespace appeared between the
        // currency symbol and the digits (`-$ 100`, `-$\t100`). Use the same
        // whitespace-tolerant backward scan as HasImmediateCurrencyPrefix —
        // walk back over whitespace to the currency symbol, then check for a
        // preceding '-'. Sign detection is still gated on a currency symbol
        // (not on a hyphen the regex already consumed as a range separator)
        // so enumeration forms like "5-10" or `1-2M` aren't negated.
        var isNegativeCurrency =
            !rawStartsWithMinus
            && category == TokenCategory.Currency
            && HasNegativeCurrencyPrefix(source, digitIndex);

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

    // Round-9: matches a currency range PREFIX whose endpoint is the next
    // numeric token. Anchored with `\z` so we only accept the suffix that
    // immediately precedes the candidate match index — no scanning past the
    // range separator into earlier currency mentions. Three shapes:
    //
    //   $1-2  /  $1–2  /  $1—2     (compact range, optional scale + spaces)
    //   $1 to 2                   ("to" range, optional scale + spaces)
    //   $1/2                      (slash range, no spaces)
    //
    // First endpoint is `[\d.,]+` with an optional [kKmMbBtT] scale suffix.
    // The trailing `\s*` covers "$1 - 2M". `(?i:to)` is matched as a whole
    // word with required surrounding whitespace so "$1tomato" doesn't trip.
    private static readonly Regex CurrencyRangePrefixPattern = new(
        // Round-17: widen `\s?` to `\s*` so arbitrary whitespace after the
        // currency symbol (e.g. `$  1-2M`, `$\t1–2M`) still detects the
        // range-context. Mirrors HasImmediateCurrencyPrefix's whitespace-
        // tolerant scan; otherwise an LLM emitting more than one space could
        // re-open the unit-compatibility hole where a non-currency citation
        // is allowed to satisfy a currency claim's second range endpoint.
        @"[\$€£]\s*\d[\d,.]*[kKmMbBtT]?\s*(?:[-\u2013\u2014/]|\s+(?i:to)\s+)\s*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Round-9: detect that a numeric token sits inside a currency range like
    /// <c>$1–2M</c> / <c>$1-2M</c> / <c>$1 to 2M</c> where the currency symbol
    /// only prefixes the first endpoint. Without this scan, the second
    /// endpoint would classify as Decimal (its immediate preceding char is
    /// the range separator) and the unit-aware citation matcher would
    /// silently accept a non-currency citation. Round-A3-rev2 (Copilot
    /// review): the lookback window was bumped from 32 to 96 chars so that
    /// a long first endpoint with grouped digits and a verbose separator
    /// (e.g. <c>"$  1,234,567,890,123,456 to 2M"</c>) cannot truncate the
    /// leading currency symbol out of the prefix and silently misclassify
    /// the second endpoint as non-currency. The regex remains anchored at
    /// the end of the window so the test still cannot drift across
    /// sentence boundaries.
    /// </summary>
    private static bool HasCurrencyRangeContext(string source, int index)
    {
        if (index <= 0)
        {
            return false;
        }
        const int Window = 96;
        var start = Math.Max(0, index - Window);
        var prefix = source.AsSpan(start, index - start).ToString();
        return CurrencyRangePrefixPattern.IsMatch(prefix);
    }

    private static TokenCategory ClassifyCategory(string raw, bool hasCurrencyContext, char following, bool scaleSetsDecimal)
    {
        if (hasCurrencyContext)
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
