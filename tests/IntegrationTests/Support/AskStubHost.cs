using System.Globalization;
using System.Net;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>Checks the local Ask launcher's port pairing before probing Functions.</summary>
internal static class AskStubHost
{
    internal const string PortSetting = "RAJFIN_ASK_STUB_PORT";
    internal const string FunctionsPortHeader = "X-Ask-Functions-Port";
    internal const string RejectionsHeader = "X-Ask-Stub-Rejections";
    internal const string ReadyPath = "/ask-stub/ready";

    internal static async Task<long?> EnsureReadyAsync(FunctionsHostFixture fixture, bool localOnly, HttpClient probe)
    {
        var address = fixture.Client.BaseAddress!;
        var host = address.IdnHost.TrimEnd('.');
        // Do not treat unsupported loopback aliases as deployed targets or grant them local auth.
        if (!fixture.IsLocal && (address.IsLoopback || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Use the launcher's localhost or 127.0.0.1 HTTPS origin for local Ask.");
        if (!fixture.IsLocal && address.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Deployed Ask requires an HTTPS Functions host.");

        long? baseline = null;
        if (fixture.IsLocal || localOnly || fixture.Configuration[PortSetting] is not null)
            baseline = await ReadRejectionsAsync(address, fixture.Configuration[PortSetting], probe);
        await fixture.EnsureHostIsRunningAsync();
        return baseline;
    }

    internal static async Task<long> ReadRejectionsAsync(Uri? address, string? stubPort, HttpClient probe)
    {
        if (address is null || !FunctionsHostFixture.IsLocalHttps(address))
            throw new InvalidOperationException("Stub-backed Ask requires a local HTTPS Functions host.");
        if (!ushort.TryParse(stubPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port == 0 || port == address.Port)
            throw new InvalidOperationException($"Start ask-chat-stub.cjs and set {PortSetting} in this terminal.");

        var readyUri = new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), port, ReadyPath).Uri;
        using var ready = await probe.GetAsync(readyUri);
        if (ready.StatusCode != HttpStatusCode.NoContent ||
            !ready.Headers.TryGetValues(FunctionsPortHeader, out var attested) ||
            !attested.SequenceEqual([address.Port.ToString(CultureInfo.InvariantCulture)]))
            throw new InvalidOperationException("The ready chat stub did not confirm the configured Functions host port.");
        if (!ready.Headers.TryGetValues(RejectionsHeader, out var values) ||
            !long.TryParse(values.SingleOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            throw new InvalidOperationException("The ready chat stub did not report a valid rejection count.");
        return count;
    }
}
