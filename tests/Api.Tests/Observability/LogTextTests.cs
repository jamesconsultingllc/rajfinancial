using FluentAssertions;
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
}
