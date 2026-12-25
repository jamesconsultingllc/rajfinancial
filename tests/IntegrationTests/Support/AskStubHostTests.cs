using System.Net;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;

namespace RajFinancial.IntegrationTests.Support;

public class AskStubHostTests
{
    private const string StubPort = "18080";
    private const string DefaultPort = "7071";
    private const string CustomPort = "17071";
    private const string LocalOrigin = $"https://localhost:{CustomPort}";
    private const string LauncherOrigin = $"https://127.0.0.1:{CustomPort}";
    private const string RemoteOrigin = $"https://example.invalid:{CustomPort}";

    [Fact]
    public async Task Deployed_attachment_scenarios_still_probe_Functions_without_a_stub()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [FunctionsHostFixture.BaseUrlSetting] = RemoteOrigin
        }).Build();
        var handler = new StubHandler(null);
        using var probe = new HttpClient(handler, disposeHandler: false);
        var fixture = new FunctionsHostFixture(config, handler);
        using var client = fixture.Client;

        var check = () => AskStubHost.EnsureReadyAsync(fixture, localOnly: false, probe);

        await check.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().Equal(new Uri(RemoteOrigin + FunctionsHostFixture.LivePath),
            new Uri(RemoteOrigin + FunctionsHostFixture.ReadyPath));
    }

    [Theory]
    [InlineData(LocalOrigin, false, StubPort, DefaultPort, HttpStatusCode.NoContent, 1)]
    [InlineData(LauncherOrigin, false, StubPort, CustomPort, HttpStatusCode.ServiceUnavailable, 1)]
    [InlineData(LauncherOrigin, true, StubPort, CustomPort, HttpStatusCode.NoContent, 3)]
    [InlineData(LocalOrigin, false, null, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("https://127.0.0.2:" + CustomPort, false, null, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("https://[::1]:" + CustomPort, false, null, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("https://localhost.:" + CustomPort, false, null, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("https://127.1:" + CustomPort, false, StubPort, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData(LocalOrigin + "/../", false, StubPort, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData(RemoteOrigin, true, StubPort, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("http://localhost:" + CustomPort, false, StubPort, CustomPort, HttpStatusCode.NoContent, 0)]
    [InlineData("http://example.invalid:" + CustomPort, false, null, CustomPort, HttpStatusCode.NoContent, 0)]
    public async Task Local_pairing_precedes_both_Functions_probes_and_does_not_replace_readiness(
        string origin, bool localOnly, string? port, string attestedPort, HttpStatusCode stubStatus, int probes)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [FunctionsHostFixture.BaseUrlSetting] = origin,
            [AskStubHost.PortSetting] = port
        }).Build();
        var handler = new StubHandler(attestedPort, status: stubStatus);
        using var probe = new HttpClient(handler, disposeHandler: false);
        var fixture = new FunctionsHostFixture(config, handler);
        using var client = fixture.Client;
        Uri[] order = [StubHandler.ReadyUri, new(LauncherOrigin + FunctionsHostFixture.LivePath),
            new(LauncherOrigin + FunctionsHostFixture.ReadyPath)];

        var check = () => AskStubHost.EnsureReadyAsync(fixture, localOnly, probe);

        await check.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().Equal(order.Take(probes));
    }

    [Theory]
    [InlineData(LocalOrigin, StubPort, LauncherOrigin)]
    [InlineData(LauncherOrigin, StubPort, LauncherOrigin)]
    [InlineData(LocalOrigin, null, LocalOrigin)]
    [InlineData(RemoteOrigin, StubPort, RemoteOrigin)]
    public void Stub_backed_localhost_targets_the_IPv4_listener_not_IPv6_on_the_same_port(
        string configured, string? stubPort, string expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [FunctionsHostFixture.BaseUrlSetting] = configured,
            [AskStubHost.PortSetting] = stubPort
        }).Build();
        using var client = new FunctionsHostFixture(config).Client;

        client.BaseAddress.Should().Be(new Uri(expected));
    }

    [Theory]
    [InlineData("https://localhost:" + DefaultPort, true)]
    [InlineData(LocalOrigin + "/", true)]
    [InlineData(LauncherOrigin, true)]
    [InlineData("http://localhost:" + DefaultPort, false)]
    [InlineData("http://127.0.0.1:" + CustomPort, false)]
    [InlineData("https://localhost.example.invalid:" + CustomPort, false)]
    [InlineData("https://127.0.0.2:" + CustomPort, false)]
    [InlineData("https://example.invalid@localhost:" + CustomPort, false)]
    [InlineData(LocalOrigin + "/other", false)]
    public void Only_fixture_local_HTTPS_hosts_can_run_stub_scenarios(string address, bool allowed)
    {
        FunctionsHostFixture.IsLocalHttps(new Uri(address)).Should().Be(allowed);
    }

    [Theory]
    [InlineData(LocalOrigin, DefaultPort, 1)]
    [InlineData(LauncherOrigin, null, 1)]
    [InlineData(LocalOrigin, CustomPort + "," + DefaultPort, 1)]
    [InlineData(RemoteOrigin, CustomPort, 0)]
    [InlineData("http://localhost:" + CustomPort, CustomPort, 0)]
    public async Task Unpaired_hosts_are_rejected_before_contacting_Functions(
        string address, string? attestedPort, int expectedStubProbes)
    {
        var handler = new StubHandler(attestedPort);
        using var probe = new HttpClient(handler);

        var check = () => AskStubHost.ReadRejectionsAsync(new Uri(address), StubPort, probe);

        await check.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().Equal(Enumerable.Repeat(StubHandler.ReadyUri, expectedStubProbes));
    }

    [Fact]
    public async Task Stub_and_Functions_cannot_share_the_same_port()
    {
        var handler = new StubHandler(CustomPort);
        using var probe = new HttpClient(handler);

        var check = () => AskStubHost.ReadRejectionsAsync(new Uri(LauncherOrigin), CustomPort, probe);

        await check.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_signed_rejection_header_is_not_a_valid_fixture_count()
    {
        using var probe = new HttpClient(new StubHandler(CustomPort, "+3"));

        var check = () => AskStubHost.ReadRejectionsAsync(new Uri(LauncherOrigin), StubPort, probe);

        await check.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task A_paired_custom_port_preserves_the_stub_rejection_counter()
    {
        var handler = new StubHandler(CustomPort);
        using var probe = new HttpClient(handler);

        var count = await AskStubHost.ReadRejectionsAsync(new Uri(LauncherOrigin), StubPort, probe);

        count.Should().Be(3);
        handler.Requests.Should().Equal(StubHandler.ReadyUri);
    }

    private sealed class StubHandler(string? attestedPort, string rejections = "3",
        HttpStatusCode status = HttpStatusCode.NoContent) : HttpMessageHandler
    {
        internal static readonly Uri ReadyUri = new($"http://127.0.0.1:{StubPort}{AskStubHost.ReadyPath}");
        internal List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            if (request.RequestUri != ReadyUri)
                return Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsolutePath == FunctionsHostFixture.LivePath
                    ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable));
            var response = new HttpResponseMessage(status);
            response.Headers.Add(AskStubHost.RejectionsHeader, rejections);
            if (attestedPort is not null) response.Headers.Add(AskStubHost.FunctionsPortHeader, attestedPort);
            return Task.FromResult(response);
        }
    }
}
