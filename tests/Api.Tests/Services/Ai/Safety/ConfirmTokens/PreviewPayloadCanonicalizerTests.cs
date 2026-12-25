using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Golden tests for <see cref="PreviewPayloadCanonicalizer"/>. The canonical
/// byte sequence and resulting SHA-256 are the wire-level identity of every
/// preview payload — divergence between issuance and verification surfaces as
/// <c>HashMismatch</c> (anti-enum: <c>AI_WRITE_REQUIRES_PREVIEW</c>). Lock the
/// behavior here with literal expected outputs so any future refactor that
/// changes byte-for-byte output will fail loudly.
/// </summary>
public class PreviewPayloadCanonicalizerTests
{
    [Fact]
    public void Canonicalize_SortsObjectKeysByOrdinal_ProducesIdenticalBytesRegardlessOfInputOrder()
    {
        var a = Parse("""{"b":2,"a":1}""");
        var b = Parse("""{"a":1,"b":2}""");

        var ca = PreviewPayloadCanonicalizer.Canonicalize(a);
        var cb = PreviewPayloadCanonicalizer.Canonicalize(b);

        ca.Should().Equal(cb);
        Encoding.UTF8.GetString(ca).Should().Be("""{"a":1,"b":2}""");
    }

    [Fact]
    public void Canonicalize_SortsNestedObjectKeysRecursively()
    {
        var input = Parse("""{"outer":{"z":1,"a":{"y":2,"b":3}}}""");

        var bytes = PreviewPayloadCanonicalizer.Canonicalize(input);

        Encoding.UTF8.GetString(bytes)
            .Should().Be("""{"outer":{"a":{"b":3,"y":2},"z":1}}""");
    }

    [Fact]
    public void Canonicalize_PreservesArrayInsertionOrder()
    {
        var input = Parse("""{"items":[3,1,2]}""");

        var bytes = PreviewPayloadCanonicalizer.Canonicalize(input);

        Encoding.UTF8.GetString(bytes).Should().Be("""{"items":[3,1,2]}""");
    }

    [Fact]
    public void Canonicalize_SortsUnicodeKeysByCodeUnitOrdinal()
    {
        // "Z" (0x5A) < "a" (0x61) < "ä" (0xE4) — strict ordinal, NOT culture-aware.
        var input = Parse("""{"ä":3,"a":2,"Z":1}""");

        var bytes = PreviewPayloadCanonicalizer.Canonicalize(input);

        // Assert key ordering semantically — STJ may escape non-ASCII to \uXXXX
        // (e.g. ä → \u00E4) on write; the canonicalizer's contract is "sort
        // keys by code-unit ordinal", not "emit unescaped UTF-8".
        using var doc = JsonDocument.Parse(bytes);
        doc.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().Equal("Z", "a", "ä");
    }

    [Fact]
    public void Canonicalize_PreservesNumericLexicalForm_DistinctHashesForOneAndOnePointZero()
    {
        var integer = Parse("""{"v":1}""");
        var decimalForm = Parse("""{"v":1.0}""");

        var hi = PreviewPayloadCanonicalizer.Sha256Hex(integer);
        var hd = PreviewPayloadCanonicalizer.Sha256Hex(decimalForm);

        hi.Should().NotBe(hd, "callers MUST normalize decimal precision before issuing the preview");
    }

    [Fact]
    public void Canonicalize_NullValueAndMissingKey_ProduceDistinctHashes()
    {
        var withNull = Parse("""{"v":null}""");
        var missing = Parse("""{}""");

        var hn = PreviewPayloadCanonicalizer.Sha256Hex(withNull);
        var hm = PreviewPayloadCanonicalizer.Sha256Hex(missing);

        hn.Should().NotBe(hm);
    }

    [Fact]
    public void Canonicalize_EscapedStrings_RoundTripCleanly()
    {
        // Quote, backslash, newline, tab — JSON's minimal mandatory escapes.
        var input = Parse("""{"s":"a\"b\\c\nd\te"}""");

        var bytes = PreviewPayloadCanonicalizer.Canonicalize(input);

        // System.Text.Json applies its own escape policy; what matters is determinism + decodability.
        using var roundTrippedDoc = JsonDocument.Parse(bytes);
        var roundTripped = roundTrippedDoc.RootElement.GetProperty("s").GetString();
        roundTripped.Should().Be("a\"b\\c\nd\te");
    }

    [Fact]
    public void Canonicalize_EmptyObject_AndEmptyArray()
    {
        Encoding.UTF8.GetString(PreviewPayloadCanonicalizer.Canonicalize(Parse("{}")))
            .Should().Be("{}");
        Encoding.UTF8.GetString(PreviewPayloadCanonicalizer.Canonicalize(Parse("[]")))
            .Should().Be("[]");
    }

    [Fact]
    public void Sha256Hex_IsDeterministic_AcrossInvocations()
    {
        var input = Parse("""{"a":1,"b":[true,false,null],"c":{"d":"x"}}""");

        var h1 = PreviewPayloadCanonicalizer.Sha256Hex(input);
        var h2 = PreviewPayloadCanonicalizer.Sha256Hex(input);

        h1.Should().Be(h2);
        h1.Should().MatchRegex("^[0-9a-f]{64}$", "lowercase hex of SHA-256");
    }

    [Fact]
    public void Sha256Hex_KeyOrderIndependence_ProducesSameHashForReorderedObjects()
    {
        var a = Parse("""{"alpha":1,"beta":{"x":2,"y":3},"gamma":[1,2,3]}""");
        var b = Parse("""{"gamma":[1,2,3],"beta":{"y":3,"x":2},"alpha":1}""");

        PreviewPayloadCanonicalizer.Sha256Hex(a)
            .Should().Be(PreviewPayloadCanonicalizer.Sha256Hex(b));
    }

    [Fact]
    public void Canonicalize_UndefinedJsonValueKind_Throws()
    {
        // Default(JsonElement) has ValueKind=Undefined.
        var undef = default(JsonElement);

        var act = () => PreviewPayloadCanonicalizer.Canonicalize(undef);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Undefined*");
    }

    [Fact]
    public void Canonicalize_BooleansAndNull_EmitJsonLiterals()
    {
        var input = Parse("""{"t":true,"f":false,"n":null}""");

        Encoding.UTF8.GetString(PreviewPayloadCanonicalizer.Canonicalize(input))
            .Should().Be("""{"f":false,"n":null,"t":true}""");
    }

    [Fact]
    public void Canonicalize_DuplicatePropertyNames_Throws()
    {
        // System.Text.Json keeps both entries when an object literal repeats a key —
        // EnumerateObject yields both. Canonicalization must reject this because
        // List<T>.Sort is not stable and RFC 8785 §3.2.3 treats duplicates as an error.
        var input = Parse("""{"a":1,"a":2}""");

        var act = () => PreviewPayloadCanonicalizer.Canonicalize(input);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Duplicate property name 'a'*");
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
