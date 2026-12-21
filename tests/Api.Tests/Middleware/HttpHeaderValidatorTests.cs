using FluentAssertions;
using RajFinancial.Api.Middleware;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Tests for <see cref="HttpHeaderValidator"/>: header names must be RFC 9110 tokens, values only
/// visible ASCII, SP and HTAB, and framing, session and redirect headers are reserved.
/// </summary>
public class HttpHeaderValidatorTests
{
    /// <summary>Every non-alphanumeric tchar of RFC 9110 §5.6.2.</summary>
    private const string ALL_TOKEN_SYMBOLS = "!#$%&'*+-.^_`|~";

    [Theory]
    [InlineData("Retry-After")]
    [InlineData("x")]
    [InlineData("X-Error-Detail")]
    [InlineData("Abc123")]
    [InlineData(ALL_TOKEN_SYMBOLS)]
    public void IsValidName_WithToken_ReturnsTrue(string name) =>
        HttpHeaderValidator.IsValidName(name).Should().BeTrue();

    [Fact]
    public void IsValidName_AcceptsEachTokenSymbolOnItsOwn()
    {
        foreach (var symbol in ALL_TOKEN_SYMBOLS)
        {
            HttpHeaderValidator.IsValidName("X" + symbol).Should().BeTrue($"'{symbol}' is a tchar");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("X Header")]
    [InlineData("X-Header:")]
    [InlineData("X-Header\r\n")]
    [InlineData("X\"Quoted\"")]
    [InlineData("X(Comment)")]
    [InlineData("X,List")]
    [InlineData("X/Slash")]
    [InlineData("X@At")]
    [InlineData("X=Equals")]
    [InlineData("X;Semi")]
    [InlineData("X[Bracket]")]
    [InlineData("X{Brace}")]
    [InlineData("X\\Backslash")]
    [InlineData("X?Question")]
    [InlineData("X<Angle>")]
    [InlineData("X-Caf\u00e9")]
    [InlineData("X-\u0130")] // Turkish dotted capital I: a letter, but not ASCII
    [InlineData("X-\uFF21")] // fullwidth A
    public void IsValidName_WithNonToken_ReturnsFalse(string? name) =>
        HttpHeaderValidator.IsValidName(name).Should().BeFalse();

    [Theory]
    [InlineData("")]
    [InlineData("30")]
    [InlineData("Bearer realm=\"api\", error=\"invalid_token\"")]
    [InlineData("a b")]
    [InlineData("a\tb")]
    [InlineData("~!@#$%^&*()_+{}|:<>?`-=[]\\;',./")]
    public void IsValidValue_WithVisibleAsciiSpaceOrTab_ReturnsTrue(string value) =>
        HttpHeaderValidator.IsValidValue(value).Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("a\rb")]
    [InlineData("a\nb")]
    [InlineData("a\0b")]
    [InlineData("a\u0001b")]
    [InlineData("a\u001Fb")]
    [InlineData("a\u007Fb")] // DEL
    [InlineData("a\u0080b")] // C1
    [InlineData("a\u0085b")] // NEL
    [InlineData("a\u009Fb")] // C1
    [InlineData("caf\u00e9")]
    [InlineData("a\u00A0b")] // no-break space
    [InlineData("a\u2028b")] // line separator
    [InlineData("a\u2029b")] // paragraph separator
    [InlineData("a\uFEFFb")] // byte-order mark
    [InlineData("\U0001F600")]
    public void IsValidValue_WithAnythingElse_ReturnsFalse(string? value) =>
        HttpHeaderValidator.IsValidValue(value).Should().BeFalse();

    [Theory]
    [InlineData("Content-Type")]
    [InlineData("content-type")]
    [InlineData("CONTENT-LENGTH")]
    [InlineData("Transfer-Encoding")]
    [InlineData("Set-Cookie")]
    [InlineData("set-cookie")]
    [InlineData("Location")]
    [InlineData("Connection")]
    public void IsReservedName_WithFramingSessionOrRedirectHeader_ReturnsTrue(string name) =>
        HttpHeaderValidator.IsReservedName(name).Should().BeTrue();

    [Theory]
    [InlineData("Retry-After")]
    [InlineData("WWW-Authenticate")]
    [InlineData("X-Error-Detail")]
    [InlineData("Content-Type-Extra")]
    public void IsReservedName_WithOtherHeader_ReturnsFalse(string name) =>
        HttpHeaderValidator.IsReservedName(name).Should().BeFalse();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("X-Header\r\nSet-Cookie: injected")]
    [InlineData("X-Caf\u00e9")]
    public void ToLoggableName_WithInvalidName_ReturnsPlaceholder(string? name) =>
        HttpHeaderValidator.ToLoggableName(name).Should().Be(HttpHeaderValidator.InvalidNamePlaceholder);

    [Fact]
    public void ToLoggableName_WithValidName_ReturnsIt() =>
        HttpHeaderValidator.ToLoggableName("Retry-After").Should().Be("Retry-After");
}
