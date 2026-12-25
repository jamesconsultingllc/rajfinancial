using AwesomeAssertions;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
/// Tests for <see cref="LogText"/>: text from exception messages is made safe for a single log
/// line before it is logged, so a URL-decoded value cannot forge log entries (CWE-117).
/// </summary>
public class LogTextTests
{
    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("a\r\nForged: entry", "a\\r\\nForged: entry")]
    [InlineData("tab\there", "tab\\there")]
    [InlineData("nul\0byte", "nul\\u0000byte")]
    [InlineData("del\u007Fchar", "del\\u007Fchar")]
    [InlineData("nel\u0085char", "nel\\u0085char")]
    [InlineData("line\u2028sep", "line\\u2028sep")]
    [InlineData("para\u2029sep", "para\\u2029sep")]
    [InlineData("caf\u00e9", "caf\u00e9")]
    public void Sanitize_EscapesControlAndLineBreakCharacters(string input, string expected) =>
        LogText.Sanitize(input).Should().Be(expected);

    public static TheoryData<string, string> OtherEscapes() => new()
    {
        // A backslash is escaped, so a literal "\n" in the input cannot pass for an escaped LF.
        { "a\\b", "a\\\\b" },
        { "literal\\nnot a break", "literal\\\\nnot a break" },
        { "\\u2028", "\\\\u2028" },
        // Bidirectional embeddings, overrides and isolates would make the line read differently.
        { "file\u202Etxt.exe", "file\\u202Etxt.exe" },
        { "\u202A\u202B\u202C\u202D", "\\u202A\\u202B\\u202C\\u202D" },
        { "\u2066\u2067\u2068\u2069", "\\u2066\\u2067\\u2068\\u2069" },
        // Zero-width characters and the byte-order mark hide text.
        { "ad\u200Bmin", "ad\\u200Bmin" },
        { "\u200C\u200D\u200E\u200F", "\\u200C\\u200D\\u200E\\u200F" },
        { "\uFEFFbom", "\\uFEFFbom" },
        // Format characters outside the BMP hide text too: a language tag letter, a musical control.
        { "ad\U000E0041min", "ad\\uDB40\\uDC41min" },
        { "ad\U0001D173min", "ad\\uD834\\uDD73min" },
        // Any other valid surrogate pair is kept.
        { "emoji\U0001F600", "emoji\U0001F600" },
    };

    [Fact]
    public void Sanitize_EscapesLoneSurrogates()
    {
        // Not theory data: xUnit serializes theory arguments, which turns a lone surrogate into U+FFFD.
        (string Input, string Expected)[] cases =
        [
            ("high\uD800alone", "high\\uD800alone"),
            ("low\uDC00alone", "low\\uDC00alone"),
            ("end\uD83D", "end\\uD83D"),
            ("\uDE00\uD83D", "\\uDE00\\uD83D"),
        ];

        foreach (var (input, expected) in cases)
        {
            LogText.Sanitize(input).Should().Be(expected, "a lone surrogate in {0} is escaped", expected);
        }
    }

    [Theory]
    [MemberData(nameof(OtherEscapes))]
    public void Sanitize_EscapesBackslashFormatAndLoneSurrogateCharacters(string input, string expected) =>
        LogText.Sanitize(input).Should().Be(expected);

    [Fact]
    public void Sanitize_WithNull_ReturnsEmpty() =>
        LogText.Sanitize(null).Should().BeEmpty();

    [Fact]
    public void Sanitize_CapsTheLengthAndMarksTheCut()
    {
        var input = new string('x', LogText.MaxLength + 100);

        var result = LogText.Sanitize(input);

        result.Should().StartWith(new string('x', LogText.MaxLength));
        result.Should().EndWith(LogText.TruncationMarker);
        result.Length.Should().Be(LogText.MaxLength + LogText.TruncationMarker.Length);
    }

    [Fact]
    public void Sanitize_CountsTheCapAfterEscaping()
    {
        var input = new string('\n', LogText.MaxLength);

        var result = LogText.Sanitize(input);

        result.Should().NotContain("\n");
        result.Length.Should().Be(LogText.MaxLength + LogText.TruncationMarker.Length);
    }

    [Fact]
    public void Sanitize_AtExactlyTheCap_IsNotMarked()
    {
        var input = new string('x', LogText.MaxLength);

        LogText.Sanitize(input).Should().Be(input);
    }

    [Theory]
    [InlineData("\n", 2)]
    [InlineData("\\", 2)]
    [InlineData("\u202E", 6)]
    [InlineData("\u0000", 6)]
    [InlineData("\U000E0041", 12)]
    [InlineData("\U0001D173", 12)]
    public void Sanitize_NeverCutsInsideAnEscape(string escaped, int escapedLength)
    {
        // The escape would end one character past the cap, so it is left out whole.
        var prefix = new string('x', LogText.MaxLength - escapedLength + 1);

        var result = LogText.Sanitize(prefix + escaped + "tail");

        result.Should().Be(prefix + LogText.TruncationMarker);
    }

    [Fact]
    public void Sanitize_WhenAnEscapeEndsExactlyAtTheCap_KeepsIt()
    {
        var prefix = new string('x', LogText.MaxLength - 2);

        LogText.Sanitize(prefix + "\n").Should().Be(prefix + "\\n");
        LogText.Sanitize(prefix + "\n" + "y").Should().Be(prefix + "\\n" + LogText.TruncationMarker);
    }

    [Fact]
    public void Sanitize_NeverCutsASurrogatePair()
    {
        var prefix = new string('x', LogText.MaxLength - 1);

        var result = LogText.Sanitize(prefix + "\U0001F600");

        result.Should().Be(prefix + LogText.TruncationMarker);
        result.Any(char.IsSurrogate).Should().BeFalse();
    }
}
