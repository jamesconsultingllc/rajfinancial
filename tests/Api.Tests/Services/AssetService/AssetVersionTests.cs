using RajFinancial.Api.Services.Versioning;
using AwesomeAssertions;
using RajFinancial.Api.Services.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

public sealed class AssetVersionTests
{
    [Fact]
    public void A_formatted_version_is_read_back_from_its_entity_tag()
    {
        var version = RecordVersion.Format([0, 0, 0, 0, 0, 1, 0x86, 0xA1]);

        version.Should().Be("00000000000186a1");
        RecordVersion.TryParseEntityTag(RecordVersion.ToEntityTag(version), out var parsed).Should().BeTrue();
        parsed.Should().Be(version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("00000000000186a1")]
    [InlineData("\"\"")]
    [InlineData("W/\"00000000000186a1\"")]
    [InlineData("\"00000000000186A1\"")]
    [InlineData("\"00000000000186a\"")]
    [InlineData("\"00000000000186a1f\"")]
    [InlineData("\"00000000000186g1\"")]
    [InlineData("\"00000000000186a1\", \"00000000000186a2\"")]
    public void Anything_but_one_version_as_the_api_returned_it_is_refused(string value) =>
        RecordVersion.TryParseEntityTag(value, out _).Should().BeFalse();
}
