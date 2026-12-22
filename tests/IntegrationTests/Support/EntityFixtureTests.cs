using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using RajFinancial.Shared.HealthContract;

namespace RajFinancial.IntegrationTests.Support;

public sealed class EntityFixtureTests
{
    private const string SQL_PORT = "1433";
    private const string FUNCTIONS_PORT = "7071";
    private const string HTTP_PREFIX = "http://";
    private const string HTTPS_PREFIX = "https://";
    private const string BEARER_PREFIX = "Authorization: Bearer ";
    private const string LOCAL_SERVER = LocalTestHost.Name + "," + SQL_PORT;
    private const string LOCAL_DATABASE = "Database=RajFinancial_Dev";
    private const string DEV_HOST = "rajfinancial-dev.database.windows.net";
    private const string DEV_CONNECTION_STRING = $"Server=tcp:{DEV_HOST},{SQL_PORT};Database=dev";
    private const string PROD_LIKE_HOST = "prod.example.test";
    private const string ALTERNATE_LOOPBACK = "127.0.0.2";
    private const string ABSOLUTE_LOCALHOST = "localhost.";
    private const string LOCAL_SUBDOMAIN = "fixture.localhost";
    private const string EXPLICIT_ALLOWLIST = DEV_HOST + ";" + EntityTestDataCleanup.ProductionSqlHost + ";" + PROD_LIKE_HOST;
    private const string PRIVATE_BODY = "private-health-sentinel";
    private const string AUTH_CHECK = $"\"{FunctionsHostFixture.NameProperty}\":\"{HealthCheckContract.AuthValidatorCheckName}\"";
    private const int EPHEMERAL_PORT = 0;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(LOCAL_SERVER)]
    [InlineData("tcp:127.0.0.1,52001")]
    public void DocumentedLocalTargetsAreAccepted(string server)
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget($"Server={server};{LOCAL_DATABASE}", isLocal: true);
        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("Server=localhost")]
    [InlineData("Server=localhost;Database=master")]
    [InlineData("Server=localhost,65536;" + LOCAL_DATABASE)]
    [InlineData("Server=" + LOCAL_SERVER + ",other;" + LOCAL_DATABASE)]
    [InlineData("Server=(localdb)other;" + LOCAL_DATABASE)]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;" + LOCAL_DATABASE)]
    [InlineData("Server=(local);" + LOCAL_DATABASE)]
    [InlineData("Server=.;" + LOCAL_DATABASE)]
    [InlineData("Server=localhost;Failover Partner=elsewhere;" + LOCAL_DATABASE)]
    [InlineData("Server=localhost;AttachDbFilename=other.mdf;" + LOCAL_DATABASE)]
    [InlineData("Server=" + DEV_HOST + ";" + LOCAL_DATABASE)]
    public void LocalModeRejectsInvalidTargetsBeforeConnecting(string connectionString)
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget(connectionString, isLocal: true, EXPLICIT_ALLOWLIST);
        validate.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(LOCAL_SERVER)]
    [InlineData(EntityTestDataCleanup.ProductionSqlHost)]
    [InlineData(PROD_LIKE_HOST)]
    public void RemoteModeCannotSelectEmailOnlyCleanupOnLocalOrProductionSql(string server)
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget(
            $"Server={server};{LOCAL_DATABASE}", isLocal: false, EXPLICIT_ALLOWLIST);
        validate.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(ALTERNATE_LOOPBACK)]
    [InlineData(ABSOLUTE_LOCALHOST)]
    [InlineData(LOCAL_SUBDOMAIN)]
    [InlineData("127.1")]
    [InlineData("0.0.0.0")]
    [InlineData(EntityTestDataCleanup.ProductionSqlHost + ".")]
    public void ExplicitAllowlistingCannotTurnALocalOrProductionSqlTargetIntoDev(string host)
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget(
            $"Server=tcp:{host},{SQL_PORT};{LOCAL_DATABASE}", isLocal: false, allowedHosts: host);
        validate.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ExplicitlyAllowedDevHostRemainsAvailableOnlyInRemoteMode()
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget(
            DEV_CONNECTION_STRING, isLocal: false, EXPLICIT_ALLOWLIST);
        validate.Should().NotThrow();
    }

    [Fact]
    public void UnlistedDevHostCannotSelectRemoteCleanup()
    {
        var validate = () => EntityTestDataCleanup.ValidateTarget(
            DEV_CONNECTION_STRING, isLocal: false, allowedHosts: string.Empty);
        validate.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(HTTPS_PREFIX + LocalTestHost.Name + ":" + FUNCTIONS_PORT, true)]
    [InlineData(HTTPS_PREFIX + LocalTestHost.Address + ":" + FUNCTIONS_PORT, true)]
    [InlineData(HTTPS_PREFIX + "func-rajfinancial-dev.azurewebsites.net", false)]
    public void StartupRetainsAuthenticationMode(string url, bool local)
    {
        var fixture = Fixture(url);
        using var client = fixture.Client;
        fixture.IsLocal.Should().Be(local);
    }

    [Theory]
    [InlineData("[::1]")]
    [InlineData("[::ffff:127.0.0.1]")]
    [InlineData(ALTERNATE_LOOPBACK)]
    [InlineData(ABSOLUTE_LOCALHOST)]
    [InlineData(LOCAL_SUBDOMAIN)]
    public void UnsupportedLoopbackCannotSelectRemoteCleanup(string host)
    {
        var create = () => Fixture($"{HTTPS_PREFIX}{host}:{FUNCTIONS_PORT}");
        create.Should().Throw<InvalidOperationException>().WithMessage("*loopback*");
    }

    [Theory]
    [InlineData("not-an-origin")]
    [InlineData("ftp://localhost")]
    [InlineData(HTTP_PREFIX + LocalTestHost.Name + ":0")]
    [InlineData(HTTP_PREFIX + LocalTestHost.Name + "/path")]
    [InlineData(HTTPS_PREFIX + "user@" + LocalTestHost.Name)]
    public void StartupRejectsInvalidOrigins(string url)
    {
        var create = () => Fixture(url);
        create.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task SharedLocalClientRejectsOriginChangesBeforeSending()
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        using var client = Fixture($"{HTTP_PREFIX}{LocalTestHost.Address}:{port}").Client;
        client.Timeout = RequestTimeout;
        foreach (var url in new[] { $"{HTTPS_PREFIX}{LocalTestHost.Address}:{port}", $"{HTTP_PREFIX}{LocalTestHost.Name}:{port}", $"{HTTP_PREFIX}{LocalTestHost.Address}:0" })
        {
            var send = () => client.GetAsync(url);
            await send.Should().ThrowAsync<InvalidOperationException>();
        }
        server.Pending().Should().BeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task AuthenticatedContactResetRejectsRedirectsAndRetainsStatusHandling(HttpStatusCode status)
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        using var client = Fixture($"{HTTP_PREFIX}{server.LocalEndpoint}").Client;
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var token = TestClaimsBuilder.JwtForAdmin(TestAuthHelper.LocalAdminEmail);
        var reset = ContactSeedingHelper.ResetAsync(client, token);
        await RespondAsync(server, $"POST {ContactSeedingHelper.ResetPath}", status, "", timeout.Token, adminToken: token);
        var finish = () => reset.WaitAsync(timeout.Token);
        if (status is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
            await finish.Should().NotThrowAsync();
        else if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            (await finish.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain($"{(int)status}");
        else
        {
            var error = (await finish.Should().ThrowAsync<HttpRequestException>()).Which;
            error.StatusCode.Should().Be(status);
            error.ToString().Should().NotContain(PRIVATE_BODY);
        }
        server.Pending().Should().BeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task LocalContactSeedRetainsStatusHandlingWithoutDisclosingData(HttpStatusCode status)
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        using var client = Fixture($"{HTTP_PREFIX}{server.LocalEndpoint}").Client;
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var contact = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var token = TestClaimsBuilder.JwtForAdmin(TestAuthHelper.LocalAdminEmail);
        var seed = ContactSeedingHelper.SeedAsync(client, token, contact, owner);
        await RespondAsync(server, $"POST {ContactSeedingHelper.SeedPath}", status,
            status == HttpStatusCode.NoContent ? "" : PRIVATE_BODY, timeout.Token, adminToken: token);
        var finish = () => seed.WaitAsync(timeout.Token);
        if (status == HttpStatusCode.NoContent)
        {
            await finish.Should().NotThrowAsync();
            return;
        }
        var error = (await finish.Should().ThrowAsync<InvalidOperationException>()).Which.ToString();
        error.Should().Contain($"{(int)status}").And.NotContain(PRIVATE_BODY)
            .And.NotContain(contact.ToString()).And.NotContain(owner.ToString());
        server.Pending().Should().BeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task LocalReadinessDoesNotExposeInvalidCharset(HttpStatusCode status)
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        var fixture = Fixture($"{HTTP_PREFIX}{server.LocalEndpoint}");
        using var client = fixture.Client;
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var check = fixture.EnsureHostIsRunningAsync();
        await RespondAsync(server, $"GET {FunctionsHostFixture.LivePath}", HttpStatusCode.OK, "", timeout.Token);
        await RespondAsync(server, $"GET {FunctionsHostFixture.ReadyPath}", status, "{}", timeout.Token,
            $"Content-Type: application/json; charset={PRIVATE_BODY}\r\n");
        var finish = () => check.WaitAsync(timeout.Token);
        var failure = (await finish.Should().ThrowAsync<InvalidOperationException>()).Which;
        failure.ToString().Should().NotContain(PRIVATE_BODY);
        if (status != HttpStatusCode.OK)
            failure.Message.Should().Contain($"{(int)status}");
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, PRIVATE_BODY)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, PRIVATE_BODY)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, PRIVATE_BODY)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "{\"detail\":\"" + PRIVATE_BODY + "\"}")]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "{\"" + FunctionsHostFixture.ChecksProperty + "\":[{" + AUTH_CHECK + "}]}")]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "{\"" + FunctionsHostFixture.ChecksProperty + "\":[{" + AUTH_CHECK + ",\"" + FunctionsHostFixture.DataProperty + "\":{}}]}")]
    public async Task LocalHealthFailuresExcludeResponseData(HttpStatusCode live, HttpStatusCode ready, string body)
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        var fixture = Fixture($"{HTTP_PREFIX}{server.LocalEndpoint}");
        using var client = fixture.Client;
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var check = fixture.EnsureHostIsRunningAsync();
        await RespondAsync(server, $"GET {FunctionsHostFixture.LivePath}", live, body, timeout.Token);
        if (live == HttpStatusCode.OK)
            await RespondAsync(server, $"GET {FunctionsHostFixture.ReadyPath}", ready, body, timeout.Token);

        var finish = () => check.WaitAsync(timeout.Token);
        var failure = (await finish.Should().ThrowAsync<InvalidOperationException>()).Which;
        failure.ToString().Should().NotContain(PRIVATE_BODY);
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect, HttpStatusCode.OK, null)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.Found, HealthCheckContract.AuthValidatorUnsignedLocal)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, HealthCheckContract.AuthValidatorUnsignedLocal)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, null)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, HealthCheckContract.AuthValidatorJwt)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, PRIVATE_BODY)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, HealthCheckContract.AuthValidatorUnsignedLocal)]
    public async Task HealthUsesOneLocalRequestPerProbeAndChecksValidator(
        HttpStatusCode live, HttpStatusCode ready, string? validator)
    {
        using var server = new TcpListener(IPAddress.Loopback, EPHEMERAL_PORT);
        server.Start();
        var fixture = Fixture($"{HTTP_PREFIX}{server.LocalEndpoint}").ForEntityScenario();
        using var client = fixture.Client;
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var check = fixture.EnsureHostIsRunningAsync();
        await RespondAsync(server, $"GET {FunctionsHostFixture.LivePath}", live, "", timeout.Token);
        if (live == HttpStatusCode.OK)
        {
            var payload = validator is null ? "" : $$$"""
                {"{{{FunctionsHostFixture.ChecksProperty}}}":[{
                  {{{AUTH_CHECK}}},
                  "{{{FunctionsHostFixture.DataProperty}}}":{"{{{HealthCheckContract.AuthValidatorDataKey}}}":"{{{validator}}}"}
                }]}
                """;
            await RespondAsync(server, $"GET {FunctionsHostFixture.ReadyPath}", ready, payload, timeout.Token);
        }

        var finish = () => check.WaitAsync(timeout.Token);
        if (ready == HttpStatusCode.OK && validator == HealthCheckContract.AuthValidatorUnsignedLocal)
        {
            await finish.Should().NotThrowAsync();
            await fixture.EnsureHostIsRunningAsync().WaitAsync(timeout.Token);
        }
        else
            (await finish.Should().ThrowAsync<InvalidOperationException>()).Which.ToString().Should().NotContain(PRIVATE_BODY);
        server.Pending().Should().BeFalse();
    }

    private static FunctionsHostFixture Fixture(string url) => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [FunctionsHostFixture.BaseUrlSetting] = url
        }).Build());

    private static async Task RespondAsync(
        TcpListener server, string path, HttpStatusCode status, string body, CancellationToken token,
        string headers = "", string? adminToken = null)
    {
        using var socket = await server.AcceptTcpClientAsync(token);
        await using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        (await reader.ReadLineAsync(token)).Should().StartWith($"{path} ");
        var authorized = false;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            authorized |= header == BEARER_PREFIX + adminToken;
        if (adminToken is not null)
            authorized.Should().BeTrue("the original request must carry the administrator token");
        var response = $"HTTP/1.1 {(int)status} {PRIVATE_BODY}\r\n{headers}Location: /redirected\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n{body}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        // Drain any remaining POST bytes until the client honors Connection: close.
        if (adminToken is not null)
            await stream.CopyToAsync(Stream.Null, token);
    }
}
