using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Shared.Contracts.Ai;
using Xunit;

namespace RajFinancial.Api.Tests.Services.Ai.Citation;

public class AiCitationValidatorTests
{
    private static AiAnsweredQuestion Build(string answer, params (decimal Value, string? Currency, string? Unit)[] citations)
    {
        var list = citations
            .Select((c, i) => new AiCitation
            {
                SourceId = $"src-{i}",
                SourceLabel = $"Source {i}",
                Value = c.Value,
                CurrencyCode = c.Currency,
                Unit = c.Unit,
            })
            .ToArray();

        return new AiAnsweredQuestion
        {
            Answer = answer,
            Question = "test question",
            Citations = list,
        };
    }

    [Fact]
    public void Validate_EmptyAnswer_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build(string.Empty));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_QualitativeAnswerNoNumerics_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Your portfolio is well diversified."));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_IntegerAnswerCitedExactly_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("You have 42 holdings.", (42m, null, "count")));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_DecimalAnswerCitedExactly_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Your APR is 4.25.", (4.25m, null, "%")));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_CurrencyWithThousandsCanonicalizesAndCites_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Your balance is $1,234.56.", (1234.56m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_PercentSuffixCanonicalizesAndCites_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Tax rate is 22%.", (22m, null, "%")));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_ScaleSuffixMillionCanonicalizesAndCites_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Net worth $3M.", (3_000_000m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_IsoDateNumbersAreExempt_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("As of 2026-04-15 your balance is $100.", (100m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_OrdinalIsExempt_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("This is your 2nd quarter review with $500 in fees.", (500m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_IdentifierLikeTokenIsExempt_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(Build("Account ABC123 has $500.", (500m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_UncitedNumeric_ReturnsFailureWithUncitedNumericKind()
    {
        var result = AiCitationValidator.Validate(Build("You have 42 holdings.", (10m, null, "count")));
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
        result.Failure.Category.Should().Be(TokenCategory.Integer);
    }

    [Fact]
    public void Validate_NumericWithEmptyCitations_ReturnsFailure()
    {
        var result = AiCitationValidator.Validate(Build("You have 42 holdings."));
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
    }

    [Fact]
    public void Validate_MultipleNumericsAllCited_ReturnsSuccess()
    {
        var result = AiCitationValidator.Validate(
            Build("You have 42 accounts totaling $100,000.",
                (42m, null, "count"),
                (100_000m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_MultipleNumericsOneMissing_ReturnsFailure()
    {
        var result = AiCitationValidator.Validate(
            Build("You have 42 accounts totaling $100,000.",
                (42m, null, "count")));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_ToleranceAllowsHalfCentRounding_ReturnsSuccess()
    {
        // Citation reports $1,234.564 (sub-cent), answer renders as $1,234.56.
        // Validator must accept via the half-cent rounding tolerance, NOT via
        // exact equality — input was previously identical and didn't actually
        // exercise the tolerance path (Copilot round 7).
        var result = AiCitationValidator.Validate(Build("Balance $1,234.56.", (1234.564m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void MalformedJson_ReturnsFailureWithMalformedJsonKind()
    {
        var result = AiCitationValidator.MalformedJson("invalid_token");
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.MalformedJson);
        result.Failure.ReasonCode.Should().Be("invalid_token");
    }

    [Fact]
    public void SchemaMismatch_ReturnsFailureWithSchemaMismatchKind()
    {
        var result = AiCitationValidator.SchemaMismatch("missing_answer");
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.SchemaMismatch);
    }

    // Documented v1 numeric-policy boundary (plan.md PR-A3 v4). Do NOT "fix"
    // these without explicitly expanding the policy.

    [Fact]
    public void KnownFalsePositive_FourDigitYearWithoutDateContext_AcceptedWhenAlsoCited()
    {
        var result = AiCitationValidator.Validate(Build("In 2026 your balance was $2026.", (2026m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void KnownFalseNegative_SpelledOutNumeralNotCaught()
    {
        var result = AiCitationValidator.Validate(Build("Your balance is twelve thousand dollars.", (1m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    // Retirement-plan identifiers (401k, 401(k), 403b, 403(b), 457b, 457(b), 529)
    // are digit-leading and would otherwise be canonicalized as numerics — worse,
    // 401k/403b would scale-suffix as 401,000 / 403,000. These are stripped before
    // numeric tokenization. (gpt-5.5 review finding, PR-A3.)

    [Theory]
    [InlineData("Your 401k balance is $100.")]
    [InlineData("Your 401(k) balance is $100.")]
    [InlineData("Your 403b balance is $100.")]
    [InlineData("Your 403(b) balance is $100.")]
    [InlineData("Your 457b balance is $100.")]
    [InlineData("Your 457(b) balance is $100.")]
    [InlineData("Your 529 plan balance is $100.")]
    // Uppercase / mixed-case variants — common in formal financial copy
    // (e.g. "401(K) Plan", "403B Account"). Regex must be case-insensitive.
    [InlineData("Your 401K balance is $100.")]
    [InlineData("Your 401(K) balance is $100.")]
    [InlineData("Your 403B balance is $100.")]
    [InlineData("Your 403(B) balance is $100.")]
    [InlineData("Your 457B balance is $100.")]
    public void RetirementPlanIdentifiersExempt_ReturnsSuccessWhenOnlyDollarAmountCited(string answer)
    {
        var result = AiCitationValidator.Validate(Build(answer, (100m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ScaleSuffix_StillCanonicalizes_AfterRetirementPlanExemption()
    {
        // Regression: ensure the retirement-plan strip didn't break $3M shorthand.
        var result = AiCitationValidator.Validate(Build("Total assets $3M.", (3_000_000m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    // Round 4: regex tightened from \b(?:401|403|457)\s*\(?[a-z]\)? to a fixed
    // (k|b) suffix set so unrecognized retirement-plan-like tokens like 401a /
    // 401q / 403c are NOT silently exempt from citation requirements. Adding a
    // citation for $100 must not cover the bare "401a" / "401q" numeric — those
    // numerics are now plain integers and require their own citation.
    [InlineData("Your 401a balance is $100.")]
    [InlineData("Your 401q balance is $100.")]
    [InlineData("Your 401x balance is $100.")]
    [InlineData("Your 403c balance is $100.")]
    public void NonRetirementPlanLikeNumeric_NotExempt_RequiresOwnCitation(string answer)
    {
        // Citation for $100 only — the leading 401a / 401q / 403c numeric is
        // expected to be flagged as uncited (NOT swallowed by the retirement-
        // plan exemption regex).
        var result = AiCitationValidator.Validate(Build(answer, (100m, "USD", null)));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void NegativeCurrency_MatchedAgainstNegativeCitation_IsValid()
    {
        // Round 5: "-$100" must canonicalize to -100 (not +100). Citation
        // value is -100; with the sign fix, the validator accepts the match.
        var result = AiCitationValidator.Validate(Build("Your loss was -$100.", (-100m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void NegativeCurrency_DoesNotMatchAgainstPositiveCitation()
    {
        // Sign fix regression: "-$100" must NOT silently be accepted by a
        // citation of +$100 (sign-blind matching is the documented bug).
        var result = AiCitationValidator.Validate(Build("Your loss was -$100.", (100m, "USD", null)));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    // Round-21: negative-currency detection must tolerate the same
    // whitespace runs between the symbol and digits that round-16 added
    // for positive-currency context (`-\$ 100`, `-\$\t100`, `-\$\u00a0100`,
    // `-\$  1234`). Otherwise `-\$ 100` classifies as Currency but the
    // `-` is not consumed, so it could match a +100 citation.
    [InlineData("Your loss was -$ 100.")]
    [InlineData("Your loss was -$  100.")]
    [InlineData("Your loss was -$\t100.")]
    [InlineData("Your loss was -$\u00a0100.")]
    [InlineData("Your loss was -€ 50.")]
    public void NegativeCurrencyWithWhitespace_MatchedAgainstNegativeCitation_IsValid(string answer)
    {
        var citationValue = answer.Contains('€') ? -50m : -100m;
        var citationCurrency = answer.Contains('€') ? "EUR" : "USD";
        var result = AiCitationValidator.Validate(Build(answer, (citationValue, citationCurrency, null)));
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Your loss was -$ 100.")]
    [InlineData("Your loss was -$\t100.")]
    [InlineData("Your loss was -$\u00a0100.")]
    public void NegativeCurrencyWithWhitespace_DoesNotMatchPositiveCitation(string answer)
    {
        // Mirror NegativeCurrency_DoesNotMatchAgainstPositiveCitation for
        // the whitespace-tolerant forms: a -$100 token must NOT be silently
        // accepted by a +100 citation regardless of how much whitespace
        // sits between the '-$' and the digits.
        var result = AiCitationValidator.Validate(Build(answer, (100m, "USD", null)));
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
    }

    [Theory]
    // Round-6 regression: bare \b529\b previously stripped any "529" —
    // including `$529` as currency or `529` as a count. Now the exemption
    // requires a following plan-context word, and a leading currency symbol
    // disqualifies the match. Citation supplied is $100 only — the bare 529
    // numeric must NOT be silently exempt.
    [InlineData("Your $529 fee is on top of $100.")]
    [InlineData("You have 529 widgets totaling $100.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S4144",
        Justification = "Identical body to NonRetirementPlanLikeNumeric_NotExempt_RequiresOwnCitation is intentional: each theory guards a distinct regression category with its own [InlineData] surface, and merging them would erase the documentation value of the separate test names.")]
    public void Bare529_NotInPlanContext_RequiresOwnCitation(string answer)
    {
        var result = AiCitationValidator.Validate(Build(answer, (100m, "USD", null)));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    // Plan-context 529 must STILL be exempt (no regression on the documented
    // exemption surface).
    [InlineData("Your 529 plan balance is $100.", 100)]
    [InlineData("Your 529 account balance is $100.", 100)]
    [InlineData("Your 529 college fund balance is $100.", 100)]
    public void PlanContext529_RemainsExempt(string answer, decimal cited)
    {
        var result = AiCitationValidator.Validate(Build(answer, (cited, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    // Round-8: "$ 529 plan" (currency symbol + whitespace) must NOT be
    // exempt as a retirement-plan token — the currency-symbol-then-space
    // form is real code/UI shorthand for monetary values that still need
    // citation. Round-10: the guard is a programmatic backward-scan over
    // any whitespace run (no longer a fixed-width regex lookbehind), so
    // multi-whitespace and tab variants are all blocked.
    [InlineData("Your $ 529 plan fee is on top of $100.")]
    [InlineData("Your $  529 plan fee is on top of $100.")]   // two spaces
    [InlineData("Your $   529 plan fee is on top of $100.")]  // three spaces
    [InlineData("Your $\t529 plan fee is on top of $100.")]  // tab
    [InlineData("Your $\u00a0529 plan fee is on top of $100.")] // NBSP
    [InlineData("Your $ \t 529 plan fee is on top of $100.")] // mixed
    public void CurrencyPrefixedSpace529_NotExempt_RequiresOwnCitation(string answer)
    {
        var result = AiCitationValidator.Validate(Build(answer, (100m, "USD", null)));
        result.IsValid.Should().BeFalse();
        // Round-10: the failure must be a numeric-coverage rejection (not a
        // schema/JSON failure) so the assertion locks in that the 529 token
        // actually reaches the numeric pass instead of being silently exempted.
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
        result.Failure.ReasonCode.Should().Be("answer_numeric_not_in_citations");
    }

    [Theory]
    // Round-16: a currency symbol followed by whitespace and then digits
    // (`$ 529`, `$\t529`, `$\u00a0529`) is unambiguously a monetary value.
    // The previous canonicalizer only checked the SINGLE character before
    // the digit for `$`/`€`/`£`, so these tokens were misclassified as
    // Integer/Decimal and `IsCategoryCompatible` would happily accept a
    // citation with `CurrencyCode == null` — a unit-compatibility hole
    // that would let a non-currency citation satisfy a currency claim.
    [InlineData("Your balance is $ 1234.")]
    [InlineData("Your balance is $  1234.")]
    [InlineData("Your balance is $\t1234.")]
    [InlineData("Your balance is $\u00a01234.")]
    public void CurrencySymbolWithWhitespace_RequiresCurrencyCitation(string answer)
    {
        // Citation provides the same numeric value but WITHOUT CurrencyCode —
        // post-fix this must fail because the answer token is now currency-
        // categorized and cannot be satisfied by a non-currency citation.
        var result = AiCitationValidator.Validate(Build(answer, (1234m, null, null)));
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
        result.Failure.ReasonCode.Should().Be("answer_numeric_not_in_citations");
    }

    [Theory]
    // Round-16 happy path: a currency citation (CurrencyCode set) DOES
    // satisfy a `$ <digits>` answer token now that whitespace-prefixed
    // currency is detected.
    [InlineData("Your balance is $ 1234.")]
    [InlineData("Your balance is $\u00a01234.")]
    public void CurrencySymbolWithWhitespace_SatisfiedByCurrencyCitation(string answer)
    {
        var result = AiCitationValidator.Validate(Build(answer, (1234m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    // Round-17: `$  1-2M` (currency symbol + multi-whitespace + range) must
    // STILL detect currency-range context for the second endpoint, so a
    // non-currency citation cannot satisfy the upper bound. Previously
    // CurrencyRangePrefixPattern only allowed 0–1 whitespace chars after
    // the symbol (`\s?`); widened to `\s*`.
    [InlineData("Range was $ 1-2M.")]      // single space
    [InlineData("Range was $  1-2M.")]     // double space
    [InlineData("Range was $   1-2M.")]    // triple space
    [InlineData("Range was $\t1-2M.")]    // tab
    [InlineData("Range was $\u00a01-2M.")] // NBSP
    [InlineData("Range was $ 1\u20132M.")] // en-dash with leading space
    public void CurrencyRangeWithMultiWhitespace_RequiresCurrencyCitation(string answer)
    {
        // Two non-currency citations covering both endpoints — must still
        // fail because both endpoints classify as Currency.
        var result = AiCitationValidator.Validate(Build(answer,
            (1_000_000m, null, null),
            (2_000_000m, null, null)));
        result.IsValid.Should().BeFalse();
        result.Failure!.Kind.Should().Be(FailureKind.UncitedNumeric);
        result.Failure.ReasonCode.Should().Be("answer_numeric_not_in_citations");
    }

    [Fact]
    public void PercentToken_DoesNotMatchAgainst_CurrencyCitation()
    {
        // Round-8: an answer of "22%" must NOT be silently satisfied by a
        // citation of "$22" (or any non-percent citation). Validator now
        // requires Unit=="%" on the citation for percent-categorized tokens.
        var result = AiCitationValidator.Validate(Build("Tax rate is 22%.", (22m, "USD", null)));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CurrencyToken_DoesNotMatchAgainst_PercentCitation()
    {
        // Inverse round-8 case: an answer of "$22" must NOT be satisfied
        // by a citation of "22%" (Unit="%" with no CurrencyCode).
        var result = AiCitationValidator.Validate(Build("Your fee is $22.", (22m, null, "%")));
        result.IsValid.Should().BeFalse();
    }

    // Round-9: currency-range context. The second endpoint of "$1–2M" /
    // "$1-2M" / "$1 to 2M" must inherit the leading currency symbol so the
    // unit-aware matcher demands a Currency citation, not just any decimal.
    // Each endpoint canonicalizes independently — "$1–2M" tokenizes as
    // "1" (currency, 1) and "2" (currency, 2,000,000). Only the second
    // endpoint receives the trailing scale suffix.
    [Theory]
    [InlineData("Range was $1–2M.")]   // en-dash
    [InlineData("Range was $1-2M.")]    // hyphen
    [InlineData("Range was $1—2M.")]   // em-dash
    [InlineData("Range was $1 to 2M.")] // "to" word
    [InlineData("Range was $1/2M.")]    // slash
    [InlineData("Range was $  1-2M.")]  // round-17: two spaces after symbol
    [InlineData("Range was $\t1–2M.")] // round-17: tab after symbol
    public void CurrencyRangeSecondEndpoint_DoesNotMatch_NonCurrencyCitation(string answer)
    {
        // $1 cited as currency, $2M (=2,000,000) cited as a plain decimal
        // (no CurrencyCode). Without round-9 currency-range context, the
        // second endpoint would classify Decimal and silently match the
        // bare 2,000,000 citation.
        var result = AiCitationValidator.Validate(Build(
            answer,
            (1m, "USD", null),
            (2_000_000m, null, null)));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("Range was $1–2M.")]
    [InlineData("Range was $1-2M.")]
    [InlineData("Range was $1—2M.")]
    [InlineData("Range was $1 to 2M.")]
    [InlineData("Range was $1/2M.")]
    public void CurrencyRangeSecondEndpoint_Matches_CurrencyCitation(string answer)
    {
        // Both endpoints cited with USD — the round-9 path treats both as
        // Currency tokens, so unit-compatibility is satisfied and the
        // numeric values match. First endpoint = $1, second = $2M = $2,000,000.
        var result = AiCitationValidator.Validate(Build(
            answer,
            (1m, "USD", null),
            (2_000_000m, "USD", null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void CurrencyRangeSecondEndpoint_LongFirstEndpoint_StillDetectsCurrencyContext()
    {
        // Round-A3-rev2 (Copilot review): a long first endpoint with grouped
        // digits and a verbose separator must still leave the leading
        // currency symbol inside the lookback window so the second
        // endpoint inherits Currency context. Pre-fix (Window=32), this
        // would truncate the "$" out of the prefix and the second
        // endpoint would silently classify Decimal and match a non-
        // currency citation. With Window=96 it must reject.
        var result = AiCitationValidator.Validate(Build(
            "Range was $  1,234,567,890,123,456 to 2M.",
            (1_234_567_890_123_456m, "USD", null),
            (2_000_000m, null, null)));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void NonCurrencyRange_SecondEndpointStaysDecimal_MatchesPlainCitation()
    {
        // Sanity: when there's no leading currency symbol, the second
        // endpoint must NOT spuriously inherit currency context. First
        // endpoint "1" canonicalizes to 1; second "2M" to 2,000,000.
        var result = AiCitationValidator.Validate(Build(
            "Range was 1–2M widgets.",
            (1m, null, null),
            (2_000_000m, null, null)));
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    // Round-11: ASCII hyphen between two digits in a non-currency range.
    // NumericTokenPattern's `-?` previously consumed the hyphen, making the
    // second endpoint tokenize as `-2` (negative count). The widened
    // range-separator detection (digit-then-hyphen-then-digit) now strips
    // the consumed `-` even without currency context, so the endpoint
    // canonicalizes to its positive value and matches a positive plain
    // citation. en-dash and em-dash already worked because the regex's
    // `-?` only consumes ASCII hyphen.
    [InlineData("Range was 1-2M widgets.")]
    [InlineData("Estimated headcount is 1-2M people.")]
    public void NonCurrencyAsciiHyphenRange_SecondEndpointStaysPositive(string answer)
    {
        var result = AiCitationValidator.Validate(Build(
            answer,
            (1m, null, null),
            (2_000_000m, null, null)));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void NonCurrencyAsciiHyphenRange_NegativeCitationDoesNotMatch()
    {
        // Regression guard: the round-11 fix must not silently accept a
        // citation of -2,000,000 as a match for the second endpoint of
        // "1-2M". The endpoint canonicalizes positive; a negative citation
        // is a real mismatch.
        var result = AiCitationValidator.Validate(Build(
            "Range was 1-2M widgets.",
            (1m, null, null),
            (-2_000_000m, null, null)));
        result.IsValid.Should().BeFalse();
    }
}
