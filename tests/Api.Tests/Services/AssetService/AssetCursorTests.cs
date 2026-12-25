using System.Buffers.Text;
using System.Text;
using AwesomeAssertions;
using RajFinancial.Api.Services.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

public class AssetCursorTests
{
    private static readonly AssetCursor Cursor =
        new(AssetSortBy.CurrentValue, Descending: true, Guid.Parse("11111111-2222-3333-4444-555555555555"), "00000000000007d1");

    [Fact]
    public void A_cursor_can_be_read_back()
    {
        AssetCursor.TryDecode(Cursor.Encode(), out var decoded).Should().BeTrue();

        decoded.Should().Be(Cursor);
    }

    [Fact]
    public void A_cursor_needs_no_escaping_in_a_url() => Cursor.Encode().Should().MatchRegex("^[A-Za-z0-9_-]{35}$");

    public static TheoryData<string> Unreadable()
    {
        var bytes = Base64Url.DecodeFromChars(Cursor.Encode());
        return new TheoryData<string>
        {
            "",
            "not-a-cursor",
            Cursor.Encode()[..^1],
            Cursor.Encode() + "A",
            Cursor.Encode() + "=",
            $" {Cursor.Encode()[1..]}",
            new string('*', 35),
            new string('é', 35),
            Encoded(bytes, 0, 2),
            Encoded(bytes, 1, 6),
            // The last character holds two unused bits, so another character can stand for the same bytes.
            Cursor.Encode()[..^1] + (char)(Cursor.Encode()[^1] + 1)
        };
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void Any_other_text_is_refused(string text)
    {
        AssetCursor.TryDecode(text, out var decoded).Should().BeFalse();

        decoded.Should().BeNull();
    }

    private static string Encoded(byte[] bytes, int index, byte value)
    {
        var changed = bytes.ToArray();
        changed[index] = value;
        return Encoding.ASCII.GetString(Base64Url.EncodeToUtf8(changed));
    }
}
