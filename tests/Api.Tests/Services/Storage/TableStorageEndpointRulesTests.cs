using AwesomeAssertions;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageEndpointRulesTests
{
    private const string SCHEME = SyntheticTableEndpoints.Scheme;
    private const string ACCOUNT = SyntheticTableEndpoints.ExampleAccount;
    private const string ACCOUNT_IN_CAPITALS = SyntheticTableEndpoints.ExampleAccountInCapitals;
    private const string HOST_SUFFIX = SyntheticTableEndpoints.PublicTableHostSuffix;
    private const string HOST = ACCOUNT + HOST_SUFFIX;
    private const string WITHOUT_SLASH = SCHEME + HOST;
    private const string CANONICAL = SyntheticTableEndpoints.Example;
    private const string EVIL_HOST = "evil.example";
    private const string MARKER = SyntheticTokenCredential.InertMarker;

    [Theory]
    [InlineData(CANONICAL)]
    [InlineData(WITHOUT_SLASH)]
    [InlineData(SCHEME + ACCOUNT_IN_CAPITALS + HOST_SUFFIX + "/")]
    [InlineData(WITHOUT_SLASH + ":443/")]
    public void TryNormalize_accepts_bare_public_cloud_table_endpoints_and_normalizes_them(string value)
    {
        var accepted = TableStorageEndpointRules.TryNormalize(value, out var endpoint);

        accepted.Should().BeTrue();
        endpoint.Should().Be(new Uri(CANONICAL));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("abcdefghijklmnopqrstuvwx")]
    public void TryNormalize_accepts_the_storage_account_name_length_boundaries(string account)
    {
        var configured = SCHEME + account + HOST_SUFFIX + "/";

        var accepted = TableStorageEndpointRules.TryNormalize(configured, out var endpoint);

        accepted.Should().BeTrue();
        endpoint.Should().Be(new Uri(configured));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(WhiteSpaceValues.Spaces)]
    [InlineData(HOST)]
    [InlineData("http://" + HOST + "/")]
    [InlineData(WITHOUT_SLASH + ":8443/")]
    [InlineData(SCHEME + MARKER + ":" + MARKER + "@" + HOST + "/")]
    [InlineData(CANONICAL + "RateLimitCounters")]
    [InlineData(CANONICAL + SyntheticTableEndpoints.SasMarkerQuery)]
    [InlineData(CANONICAL + "?")]
    [InlineData(CANONICAL + "#fragment")]
    [InlineData(SCHEME + ACCOUNT + ".blob.core.windows.net/")]
    [InlineData(SCHEME + ACCOUNT + ".table.core.chinacloudapi.cn/")]
    [InlineData(SCHEME + ACCOUNT + ".table.cosmos.azure.com/")]
    [InlineData("https://127.0.0.1:10002/devstoreaccount1")]
    [InlineData(SCHEME + "ab" + HOST_SUFFIX + "/")]
    [InlineData(SCHEME + "abcdefghijklmnopqrstuvwxy" + HOST_SUFFIX + "/")]
    [InlineData(SCHEME + "example-fake" + HOST_SUFFIX + "/")]
    [InlineData(WITHOUT_SLASH + "." + EVIL_HOST + "/")]
    [InlineData(SCHEME + EVIL_HOST + "/?host=" + HOST)]
    [InlineData(WITHOUT_SLASH + "./")]
    [InlineData(SCHEME + "xn--" + ACCOUNT + "-abc" + HOST_SUFFIX + "/")]
    [InlineData(CANONICAL + "%2F")]
    // Text a URI parser would normalize into the bare endpoint is rejected as written.
    [InlineData(CANONICAL + "stale/..")]
    [InlineData(CANONICAL + "./")]
    [InlineData(SCHEME + "@" + HOST + "/")]
    [InlineData(WITHOUT_SLASH + ":0443/")]
    [InlineData(WITHOUT_SLASH + "\\")]
    [InlineData("HTTPS://" + HOST + "/")]
    [InlineData(SCHEME + ACCOUNT + ".TABLE.CORE.WINDOWS.NET/")]
    [InlineData(" " + CANONICAL + " ")]
    [InlineData(CANONICAL + "\n")]
    [InlineData(SCHEME + ACCOUNT + "\u3002table\u3002core\u3002windows\u3002net/")]
    [InlineData(SCHEME + ACCOUNT + "\uFF0Etable\uFF0Ecore\uFF0Ewindows\uFF0Enet/")]
    [InlineData(SCHEME + "ex\u0430mplefake01" + HOST_SUFFIX + "/")]
    [InlineData(SCHEME + EVIL_HOST + "\\@" + HOST + "/")]
    [InlineData(SCHEME + ACCOUNT + "%2Etable.core.windows.net/")]
    public void TryNormalize_rejects_anything_but_a_bare_public_cloud_table_endpoint(string? value)
    {
        var accepted = TableStorageEndpointRules.TryNormalize(value, out var endpoint);

        accepted.Should().BeFalse();
        endpoint.Should().BeNull();
    }
}
