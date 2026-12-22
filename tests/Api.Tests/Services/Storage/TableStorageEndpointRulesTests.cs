using FluentAssertions;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageEndpointRulesTests
{
    private const string Canonical = "https://examplefake01.table.core.windows.net/";

    [Theory]
    [InlineData("https://examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net")]
    [InlineData("https://EXAMPLEFAKE01.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net:443/")]
    public void TryNormalize_accepts_bare_public_cloud_table_endpoints_and_normalizes_them(string value)
    {
        var accepted = TableStorageEndpointRules.TryNormalize(value, out var endpoint);

        accepted.Should().BeTrue();
        endpoint.Should().Be(new Uri(Canonical));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("abcdefghijklmnopqrstuvwx")]
    public void TryNormalize_accepts_the_storage_account_name_length_boundaries(string account)
    {
        var accepted = TableStorageEndpointRules.TryNormalize($"https://{account}.table.core.windows.net/", out var endpoint);

        accepted.Should().BeTrue();
        endpoint.Should().Be(new Uri($"https://{account}.table.core.windows.net/"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("examplefake01.table.core.windows.net")]
    [InlineData("http://examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net:8443/")]
    [InlineData("https://" + SyntheticTokenCredential.InertMarker + ":" + SyntheticTokenCredential.InertMarker + "@examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net/RateLimitCounters")]
    [InlineData("https://examplefake01.table.core.windows.net/?sv=2024-01-01&sig=" + SyntheticTokenCredential.InertMarker)]
    [InlineData("https://examplefake01.table.core.windows.net/?")]
    [InlineData("https://examplefake01.table.core.windows.net/#fragment")]
    [InlineData("https://examplefake01.blob.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.chinacloudapi.cn/")]
    [InlineData("https://examplefake01.table.cosmos.azure.com/")]
    [InlineData("https://127.0.0.1:10002/devstoreaccount1")]
    [InlineData("https://ab.table.core.windows.net/")]
    [InlineData("https://abcdefghijklmnopqrstuvwxy.table.core.windows.net/")]
    [InlineData("https://example-fake.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net.evil.example/")]
    [InlineData("https://evil.example/?host=examplefake01.table.core.windows.net")]
    [InlineData("https://examplefake01.table.core.windows.net./")]
    [InlineData("https://xn--examplefake01-abc.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net/%2F")]
    // Text a URI parser would normalize into the bare endpoint is rejected as written.
    [InlineData("https://examplefake01.table.core.windows.net/stale/..")]
    [InlineData("https://examplefake01.table.core.windows.net/./")]
    [InlineData("https://@examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01.table.core.windows.net:0443/")]
    [InlineData("https://examplefake01.table.core.windows.net\\")]
    [InlineData("HTTPS://examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01.TABLE.CORE.WINDOWS.NET/")]
    [InlineData(" https://examplefake01.table.core.windows.net/ ")]
    [InlineData("https://examplefake01.table.core.windows.net/\n")]
    [InlineData("https://examplefake01\u3002table\u3002core\u3002windows\u3002net/")]
    [InlineData("https://examplefake01\uFF0Etable\uFF0Ecore\uFF0Ewindows\uFF0Enet/")]
    [InlineData("https://ex\u0430mplefake01.table.core.windows.net/")]
    [InlineData("https://evil.example\\@examplefake01.table.core.windows.net/")]
    [InlineData("https://examplefake01%2Etable.core.windows.net/")]
    public void TryNormalize_rejects_anything_but_a_bare_public_cloud_table_endpoint(string? value)
    {
        var accepted = TableStorageEndpointRules.TryNormalize(value, out var endpoint);

        accepted.Should().BeFalse();
        endpoint.Should().BeNull();
    }
}
