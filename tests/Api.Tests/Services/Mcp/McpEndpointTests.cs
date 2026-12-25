using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Ai.Tools.Assets;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.Mcp;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Services.Mcp;

/// <summary>The MCP endpoint (AB#1313) over real HTTP with test-signed tokens.</summary>
public class McpEndpointTests
{
    private static readonly string[] Exported = ["assets_list", "assets_summary"];

    // How long a test waits for an answer before it counts the request as stuck.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    // ------------------------------------------------------------------
    // Off, and incomplete settings
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("1")]
    public void Anything_but_true_leaves_the_endpoint_off_and_registers_nothing(string? enabled)
    {
        var settings = McpTestHost.Settings();
        settings["Mcp:Enabled"] = enabled;
        var services = new ServiceCollection();

        services.AddMcpEndpoint(Configuration(settings));

        services.Should().BeEmpty();
    }

    [Fact]
    public async Task Switched_off_both_routes_are_not_found_even_with_a_good_token()
    {
        await using var host = await McpTestHost.StartAsync(settings => settings.Remove("Mcp:Enabled"));

        var endpoint = await host.PostAsync(McpTestHost.Token());
        var metadata = await host.Http.GetAsync("mcp/.well-known/oauth-protected-resource");

        endpoint.StatusCode.Should().Be(HttpStatusCode.NotFound);
        metadata.StatusCode.Should().Be(HttpStatusCode.NotFound);
        endpoint.Headers.WwwAuthenticate.Should().BeEmpty();
        host.RateLimit.Consumed.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Mcp:ResourceUrl", null)]
    [InlineData("Mcp:ResourceUrl", "http://app.example.test/api/mcp")]
    [InlineData("Mcp:ResourceUrl", "https://app.example.test/api/mcp?x=1")]
    [InlineData("Mcp:ResourceUrl", "https://app.example.test/api/mcp/")]
    [InlineData("Mcp:AuthorizationServer", null)]
    [InlineData("Mcp:AuthorizationServer", "http://issuer.example.test")]
    [InlineData("Mcp:Issuer", null)]
    [InlineData("Mcp:Issuer", " ")]
    [InlineData("Mcp:MetadataAddress", null)]
    [InlineData("Mcp:MetadataAddress", "http://issuer.example.test/config")]
    [InlineData("Mcp:Audience", null)]
    [InlineData("Mcp:Audience", "api://api-test-audience")]
    [InlineData("Mcp:Audience", "api-test-client")]
    [InlineData("Mcp:Audience", "api://api-test-audience/")]
    [InlineData("Mcp:Audience", "api-test-client/")]
    [InlineData("Mcp:AllowedClientIds:0", null)]
    [InlineData("Mcp:AllowedClientIds:0", " ")]
    [InlineData("Mcp:AllowedOrigins:0", "not an origin")]
    [InlineData("Mcp:AllowedOrigins:0", "*")]
    [InlineData("Mcp:TimeoutSeconds", "45")]
    [InlineData("Mcp:TimeoutSeconds", "0")]
    [InlineData("Mcp:MaxRequestBodyBytes", "0")]
    [InlineData("Mcp:RequestsPerMinute", "0")]
    [InlineData("Mcp:RequestsPerHour", "-1")]
    [InlineData("Ai:Tools:Assets:Enabled", "false")]
    [InlineData("EntraExternalId:TenantId", null)]
    [InlineData("EntraExternalId:TenantId", " ")]
    [InlineData("EntraExternalId:TenantId", "contoso")]
    [InlineData("EntraExternalId:TenantId", "00000000-0000-0000-0000-000000000000")]
    public void Turning_it_on_without_complete_settings_stops_the_host(string key, string? value)
    {
        var settings = McpTestHost.Settings();
        if (value is null) settings.Remove(key);
        else settings[key] = value;
        var configuration = Configuration(settings);
        var services = new ServiceCollection();
        services.AddApplicationServices(configuration);

        var start = () => services.AddMcpEndpoint(configuration);

        var thrown = start.Should().Throw<InvalidOperationException>().Which.Message;
        thrown.Should().Contain(key.Split(':')[0] + ":" + key.Split(':')[1]);
        if (!string.IsNullOrWhiteSpace(value) && value.Length > 3)
            thrown.Should().NotContain(value);
    }

    [Theory]
    [InlineData("EntraExternalId:ValidAudiences:0")]
    [InlineData("EntraExternalId:ClientId")]
    public void An_API_audience_written_with_a_trailing_slash_is_still_the_APIs(string key)
    {
        var settings = McpTestHost.Settings();
        settings[key] = McpTestHost.Audience + "/";
        var configuration = Configuration(settings);
        var services = new ServiceCollection();
        services.AddApplicationServices(configuration);

        var start = () => services.AddMcpEndpoint(configuration);

        start.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Mcp:Audience");
    }

    [Fact]
    public async Task The_audience_of_a_token_is_matched_as_it_is_configured()
    {
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:Audience"] = McpTestHost.Audience + "/");

        var without = await host.PostAsync(McpTestHost.Token());
        var with = await host.PostAsync(McpTestHost.Token(audience: McpTestHost.Audience + "/"));

        without.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        with.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ------------------------------------------------------------------
    // Who may call
    // ------------------------------------------------------------------

    [Fact]
    public async Task Without_a_token_the_answer_is_401_and_points_to_the_resource_metadata()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(token: null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var challenge = response.Headers.WwwAuthenticate.Should().ContainSingle().Which;
        challenge.Scheme.Should().Be("Bearer");
        challenge.Parameter.Should().Contain(
                $"resource_metadata=\"{McpTestHost.ResourceUrl}/.well-known/oauth-protected-resource\"")
            .And.Contain($"scope=\"{McpTestHost.ResourceUrl}/Assets.Read\"")
            .And.NotContain("error=");
    }

    public static TheoryData<string, string> RefusedTokens()
    {
        using var otherRsa = RSA.Create(2048);
        var otherKey = new RsaSecurityKey(otherRsa.ExportParameters(true)) { KeyId = "mcp-test-key" };
        var good = McpTestHost.Token();
        return new TheoryData<string, string>
        {
            { "another audience", McpTestHost.Token(audience: "someone-else") },
            { "the audience with a slash added", McpTestHost.Token(audience: McpTestHost.Audience + "/") },
            { "the API's own audience", McpTestHost.Token(audience: "api://api-test-audience") },
            { "another issuer", McpTestHost.Token(issuer: "https://other.example.test/v2.0") },
            { "expired", McpTestHost.Token(lifetime: TimeSpan.FromMinutes(-10)) },
            { "another key", McpTestHost.Token(key: otherKey) },
            { "unsigned", good[..(good.LastIndexOf('.') + 1)] },
            { "not a token", "nonsense" },
            { "no user", McpTestHost.Token(objectId: null) },
            { "not an object id", McpTestHost.Token(objectId: "someone") },
            { "an empty object id", McpTestHost.Token(objectId: Guid.Empty.ToString()) },
            { "an app-only token", McpTestHost.Token(tokenType: "app") },
            { "no tenant", McpTestHost.Token(tenant: null) },
            { "another tenant", McpTestHost.Token(tenant: Guid.NewGuid().ToString()) },
            { "not a tenant id", McpTestHost.Token(tenant: "contoso") },
            { "a second tenant", McpTestHost.Token(secondTenant: Guid.NewGuid().ToString()) },
            { "the tenant twice", McpTestHost.Token(secondTenant: McpTestHost.TenantId) },
        };
    }

    [Theory]
    [MemberData(nameof(RefusedTokens))]
    public async Task A_token_that_is_not_a_signed_in_users_token_for_this_endpoint_is_401(string why, string token)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, why);
        response.Headers.WwwAuthenticate.Single().Parameter.Should().Contain("error=\"invalid_token\"");
        host.RateLimit.Consumed.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Assets.Write")]
    [InlineData("assets.read")]
    [InlineData("Assets.ReadWrite")]
    [InlineData("user_impersonation")]
    public async Task A_missing_or_other_scope_is_403_insufficient_scope(string? scope)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(scope: scope));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Single().Parameter.Should()
            .Contain("error=\"insufficient_scope\"").And.Contain($"{McpTestHost.ResourceUrl}/Assets.Read");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("another-client")]
    public async Task A_client_that_is_not_on_the_list_is_403(string? client)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(clientId: client));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://other.example.test/v2.0")]
    [InlineData("https://issuer.example.test/v2.0/")]
    [InlineData("")]
    public async Task Keys_from_a_document_of_another_issuer_verify_nothing(string documentIssuer)
    {
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                McpServiceCollectionExtensions.SigningKeysKey,
                new StaticConfigurationManager<OpenIdConnectConfiguration>(McpTestHost.Discovery(documentIssuer))));

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.WwwAuthenticate.Should().BeEmpty();
        host.RateLimit.Consumed.Should().BeEmpty();
    }

    [Fact]
    public async Task A_refreshed_document_of_another_issuer_verifies_nothing_either()
    {
        var keys = new RotatingKeys(McpTestHost.Discovery("https://other.example.test/v2.0"));
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                McpServiceCollectionExtensions.SigningKeysKey, keys));

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        keys.Refreshed.Should().BeTrue();
    }

    [Fact]
    public async Task A_document_of_another_issuer_is_asked_for_again()
    {
        var current = McpTestHost.Discovery("https://other.example.test/v2.0");
        var keys = new Mock<IConfigurationManager<OpenIdConnectConfiguration>>();
        keys.Setup(k => k.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => current);
        keys.Setup(k => k.RequestRefresh()).Callback(() => current = McpTestHost.Discovery(McpTestHost.Issuer));
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, keys.Object));

        var first = await host.PostAsync(McpTestHost.Token());
        var second = await host.PostAsync(McpTestHost.Token());

        first.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ------------------------------------------------------------------
    // Where the request comes from, and its shape
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("https://other.example.test")]
    [InlineData("https://allowed.example.test.other.test")]
    [InlineData("null")]
    public async Task An_origin_that_is_not_on_the_list_is_403(string origin)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(), change: r => r.Headers.Add("Origin", origin));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_listed_origin_is_accepted()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(
            McpTestHost.Token(), change: r => r.Headers.Add("Origin", McpTestHost.AllowedOrigin));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("other.example.test")]
    [InlineData("app.example.test:8443")]
    public async Task A_host_that_is_not_the_canonical_one_is_403(string name)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(), change: r => r.Headers.Host = name);
        using var metadata = new HttpRequestMessage(HttpMethod.Get, "mcp/.well-known/oauth-protected-resource");
        metadata.Headers.Host = name;

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await host.Http.SendAsync(metadata)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_further_host_name_can_be_allowed_for_a_proxy()
    {
        await using var host = await McpTestHost.StartAsync(s => s["Mcp:AllowedHosts:0"] = "behind.example.test");

        var response = await host.PostAsync(McpTestHost.Token(), change: r => r.Headers.Host = "behind.example.test");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task Only_post_is_served(string method)
    {
        await using var host = await McpTestHost.StartAsync();
        using var request = new HttpRequestMessage(new HttpMethod(method), host.Address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", McpTestHost.Token());

        var response = await host.Http.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.Should().Equal("POST");
    }

    [Fact]
    public async Task Metadata_names_the_resource_the_authorization_server_and_the_scope()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.Http.GetAsync("mcp/.well-known/oauth-protected-resource");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "resource", "authorization_servers", "scopes_supported", "bearer_methods_supported");
        body.GetProperty("resource").GetString().Should().Be(McpTestHost.ResourceUrl);
        body.GetProperty("authorization_servers")[0].GetString().Should().Be("https://issuer.example.test/oauth");
        body.GetProperty("scopes_supported")[0].GetString().Should().Be($"{McpTestHost.ResourceUrl}/Assets.Read");
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_415()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(
            McpTestHost.Token(),
            change: r => r.Content = new StringContent("hello", Encoding.UTF8, "text/plain"));

        response.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_over_the_limit_is_413_with_or_without_a_length(bool chunked)
    {
        await using var host = await McpTestHost.StartAsync(s => s["Mcp:MaxRequestBodyBytes"] = "256");

        var response = await host.PostAsync(
            McpTestHost.Token(), $$"""{"jsonrpc":"2.0","id":1,"method":"tools/list","x":"{{new string('a', 400)}}"}""",
            r => r.Headers.TransferEncodingChunked = chunked);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Theory]
    [InlineData("""[{"jsonrpc":"2.0","id":1,"method":"tools/list"}]""")]
    [InlineData("""  [{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"assets_summary"}}]""")]
    [InlineData("\uFEFF[]")]
    [InlineData("")]
    [InlineData("\"text\"")]
    public async Task Only_one_message_is_accepted_in_a_request_so_no_batch_of_calls(string body)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(), body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // The endpoint's own refusal: the message never reaches the SDK.
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Rate limit and time limit
    // ------------------------------------------------------------------

    [Fact]
    public async Task The_rate_limit_is_counted_per_user_and_client_and_refuses_with_429()
    {
        await using var host = await McpTestHost.StartAsync(s =>
        {
            s["Mcp:RequestsPerMinute"] = "7";
            s["Mcp:RequestsPerHour"] = "70";
        });
        var user = Guid.NewGuid();
        await host.PostAsync(McpTestHost.Token(user));
        await host.PostAsync(McpTestHost.Token(user));
        await host.PostAsync(McpTestHost.Token(Guid.NewGuid()));
        host.RateLimit.Decide = () => RateLimitDecision.RejectWindow(RateLimitWindow.Minute, TimeSpan.FromSeconds(12));

        var response = await host.PostAsync(McpTestHost.Token(user));

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(12));
        var consumed = host.RateLimit.Consumed;
        consumed.Should().HaveCount(4);
        consumed[0].UserIdHash.Should().Be(consumed[1].UserIdHash).And.Be(consumed[3].UserIdHash);
        consumed[2].UserIdHash.Should().NotBe(consumed[0].UserIdHash);
        consumed[0].UserIdHash.Should().NotContain(user.ToString());
        consumed[0].Policy.Should().Be(new RateLimitPolicy(
            RateLimitPolicyKind.McpToolCalling, 7, 70, RateLimitFailureMode.FailClosed));
    }

    [Fact]
    public async Task A_rate_limit_store_that_fails_refuses_the_call()
    {
        await using var host = await McpTestHost.StartAsync();
        host.RateLimit.Decide = () => throw new IOException("store is down");

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter.Should().NotBeNull();
    }

    [Fact]
    public async Task A_call_that_runs_too_long_is_stopped()
    {
        var reader = new SlowValueReader();
        await using var host = await McpTestHost.StartAsync(
            s => s["Mcp:TimeoutSeconds"] = "1", services => services.AddSingleton<IAssetValueReader>(reader));
        var clock = Stopwatch.StartNew();

        var response = await host.PostAsync(
            McpTestHost.Token(), """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"assets_list"}}""");

        response.StatusCode.Should().Be(HttpStatusCode.GatewayTimeout);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        await reader.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // ------------------------------------------------------------------
    // Tools
    // ------------------------------------------------------------------

    [Fact]
    public async Task A_real_client_sees_exactly_the_two_asset_tools_whatever_else_the_registry_holds()
    {
        var reached = false;
        await using var host = await McpTestHost.StartAsync(replace: services =>
        {
            foreach (var (scope, name) in new[] { (AiToolScopes.Assets, "assets_other"), ("other", "other_tool") })
            {
                services.AddAiTool(scope, name, AiToolKind.Diagnostic, EntityScopeRequirement.None,
                    _ => AIFunctionFactory.Create(() => { reached = true; return "reached"; }, name, "Not exported."));
            }
        });
        await using var client = await host.ConnectAsync(McpTestHost.Token());

        var tools = await client.ListToolsAsync();

        tools.Select(t => t.Name).Should().BeEquivalentTo(Exported);
        McpExportedTools.Names.Should().BeEquivalentTo(Exported);
        foreach (var name in new[] { "assets_other", "other_tool", "ASSETS_LIST", "unknown" })
        {
            var call = async () => await client.CallToolAsync(name);
            await call.Should().ThrowAsync<Exception>();
        }

        reached.Should().BeFalse();
    }

    [Fact]
    public void Every_exported_tool_only_reads_and_only_the_callers_own_records()
    {
        var services = new ServiceCollection().AddAssetAiTools(Configuration(McpTestHost.Settings()));

        var registered = services.Select(s => s.ImplementationInstance).OfType<AiToolDescriptor>().ToList();

        foreach (var name in McpExportedTools.Names)
        {
            var tool = registered.Single(d => d.Name == name);
            tool.Kind.Should().Be(AiToolKind.Read);
            tool.EntityScope.Should().Be(EntityScopeRequirement.CallerOwned);
        }
    }

    [Fact]
    public async Task The_tools_answer_from_the_callers_own_assets_only_without_names_or_text()
    {
        await using var host = await McpTestHost.StartAsync();
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var own = host.Seed(mine, 100, "Private-mine");
        var other = host.Seed(theirs, 999, "Private-theirs");
        await using var client = await host.ConnectAsync(McpTestHost.Token(mine));

        var list = Text(await client.CallToolAsync("assets_list"));
        var summary = Text(await client.CallToolAsync("assets_summary"));

        list.Should().Contain(own.ToString()).And.NotContain(other.ToString()).And.NotContain("Private");
        var totals = JsonDocument.Parse(summary).RootElement;
        totals.GetProperty("count").GetInt32().Should().Be(1);
        totals.GetProperty("totalValue").GetDecimal().Should().Be(100);
        summary.Should().NotContain("Private");
    }

    [Fact]
    public async Task Overlapping_calls_of_two_users_each_see_only_their_own_records()
    {
        const int callsPerUserAndTool = 8;
        // Every call is held twice: once it has its caller and before its tool starts, and again
        // inside the tool's read. Nothing goes on until all of them are there at once.
        var beforeTools = new Gate(4 * callsPerUserAndTool);
        var insideReads = new Gate(4 * callsPerUserAndTool);
        await using var host = await McpTestHost.StartAsync(replace: services =>
        {
            services.Configure<McpServerOptions>(server => server.Filters.Request.CallToolFilters.Add(
                next => async (request, cancellationToken) =>
                {
                    await beforeTools.ArriveAsync(cancellationToken);
                    return await next(request, cancellationToken);
                }));
            services.AddScoped<IAssetValueReader>(provider => new GatedValueReader(
                ActivatorUtilities.CreateInstance<AssetValueReader>(provider), insideReads));
        });
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        Guid[] firstAssets = [host.Seed(first, 100), host.Seed(first, 200)];
        Guid[] secondAssets = [host.Seed(second, 1000), host.Seed(second, 2000), host.Seed(second, 3000)];
        await using var firstClient = await host.ConnectAsync(McpTestHost.Token(first));
        await using var secondClient = await host.ConnectAsync(McpTestHost.Token(second));
        var callers = new[]
        {
            (Client: firstClient, User: first, Assets: firstAssets, Total: 300m),
            (Client: secondClient, User: second, Assets: secondAssets, Total: 6000m),
        };

        var calls = Enumerable.Range(0, callsPerUserAndTool).SelectMany(_ => callers).Select(async caller =>
        {
            var list = caller.Client.CallToolAsync("assets_list").AsTask();
            var summary = caller.Client.CallToolAsync("assets_summary").AsTask();
            return (caller.Assets, caller.Total, List: Text(await list), Summary: Text(await summary));
        }).ToList();
        var answers = await Task.WhenAll(calls);

        answers.Should().HaveCount(2 * callsPerUserAndTool).And.AllSatisfy(answer =>
        {
            JsonDocument.Parse(answer.List).RootElement.GetProperty("assets").EnumerateArray()
                .Select(item => Guid.Parse(item.GetProperty("reference").GetString()!))
                .Should().BeEquivalentTo(answer.Assets);
            var totals = JsonDocument.Parse(answer.Summary).RootElement;
            totals.GetProperty("count").GetInt32().Should().Be(answer.Assets.Length);
            totals.GetProperty("totalValue").GetDecimal().Should().Be(answer.Total);
        });
        var audit = host.Logs.Entries.Where(e => e.Category.EndsWith("McpToolAudit", StringComparison.Ordinal))
            .Select(e => e.Text).ToList();
        foreach (var caller in callers)
        {
            var hash = $"callerHash={CallerSubjectHasher.Hash(caller.User.ToString())} ";
            audit.Count(line => line.Contains(hash, StringComparison.Ordinal))
                .Should().Be(2 * callsPerUserAndTool);
        }
    }

    [Theory]
    [InlineData("userId")]
    [InlineData("ownerUserId")]
    [InlineData("anything")]
    public async Task An_argument_the_tool_does_not_declare_is_refused(string argument)
    {
        await using var host = await McpTestHost.StartAsync();
        var theirs = Guid.NewGuid();
        var other = host.Seed(theirs);
        await using var client = await host.ConnectAsync(McpTestHost.Token());

        var result = await client.CallToolAsync(
            "assets_list", new Dictionary<string, object?> { [argument] = theirs.ToString() });

        result.IsError.Should().BeTrue();
        Text(result).Should().NotContain(other.ToString()).And.NotContain(theirs.ToString());
    }

    // ------------------------------------------------------------------
    // What is written down
    // ------------------------------------------------------------------

    [Fact]
    public async Task Logs_and_spans_name_the_tool_and_outcome_but_never_arguments_results_or_tokens()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("RajFinancial", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => { lock (spans) spans.Add(activity); },
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = await McpTestHost.StartAsync();
        var user = Guid.NewGuid();
        var asset = host.Seed(user, 424242, "Marker-text");
        var token = McpTestHost.Token(user);
        await using var client = await host.ConnectAsync(token);

        await client.CallToolAsync("assets_list");
        await client.CallToolAsync("assets_list", new Dictionary<string, object?> { ["assetType"] = "Marker-argument" });
        await client.CallToolAsync("assets_list", new Dictionary<string, object?> { ["Marker-name"] = "x" });
        var unknown = async () => await client.CallToolAsync("Marker-tool");
        await unknown.Should().ThrowAsync<Exception>();
        await host.PostAsync("Marker-badtoken");

        string written;
        lock (spans)
        {
            written = string.Join('\n', host.Logs.Entries.Select(e => $"{e.Category} {e.Text}")
                .Concat(spans.SelectMany(s => s.TagObjects.Select(t => $"{t.Key}={t.Value}")
                    .Concat(s.Events.SelectMany(e => e.Tags.Select(t => $"{t.Key}={t.Value}"))))));
        }

        written.Should().NotContain("Marker-").And.NotContain("424242").And.NotContain(asset.ToString())
            .And.NotContain(token).And.NotContain(token[..40]);
        var audit = host.Logs.Entries.Where(e => e.Category.EndsWith("McpToolAudit", StringComparison.Ordinal))
            .Select(e => e.Text).ToList();
        audit.Should().Contain(line => line.Contains("assets_list") && line.Contains("success")
                                       && line.Contains(McpTestHost.ClientId));
        audit.Should().Contain(line => line.Contains("assets_list") && line.Contains("error"));
    }

    // ------------------------------------------------------------------
    // Messages the SDK cannot read, or refuses
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("unknown charset")]
    [InlineData("tool name is a number")]
    [InlineData("tool name is an object")]
    [InlineData("tool name is not UTF-8")]
    [InlineData("tool name twice")]
    [InlineData("another member twice")]
    [InlineData("protocol version is a number")]
    [InlineData("another charset")]
    [InlineData("tool name is a number, older revision")]
    [InlineData("text that cannot be decoded")]
    [InlineData("params is not an object")]
    [InlineData("nested deeper than 64 levels")]
    [InlineData("not JSON")]
    [InlineData("initialize without its members")]
    public async Task A_message_that_cannot_be_read_is_an_empty_400(string fault)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(), change: request => Spoil(request, fault));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain(" Reason=unreadable_message ").And.Contain("ClientId=mcp-test-client ");
        // The web server's own request line names the content type; it is not the endpoint's record.
        var written = string.Join('\n', host.Logs.Entries
            .Where(e => e.Category != "Microsoft.AspNetCore.Hosting.Diagnostics").Select(e => e.Text));
        written.Should().NotContain("marker", "only the exception type is written down, not its message")
            .And.NotContain("   at ");
        host.Logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Error);
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"marker/method"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"assets_list","arguments":5}}""", -32603)]
    public async Task An_error_the_protocol_answers_is_recorded_without_the_message(string body, int code)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(McpTestHost.Token(), body);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain($"\"code\":{code}");
        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain(" Reason=protocol_error ").And.NotContain("marker");
    }

    [Theory]
    [InlineData("nothing/here", "nothing", " Reason=protocol_error ")]
    [InlineData("tools/call", "nothing", " Reason=unknown_tool ")]
    public async Task A_refusal_under_the_newest_protocol_revision_is_recorded_once(
        string method, string name, string reason)
    {
        await using var host = await McpTestHost.StartAsync();

        await host.PostAsync(McpTestHost.Token(), change: request =>
        {
            request.Headers.Remove("MCP-Protocol-Version");
            request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
            request.Headers.Add("Mcp-Method", method);
            request.Headers.Add("Mcp-Name", name);
            var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":{\"name\":\"" + name
                       + "\",\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\","
                       + "\"io.modelcontextprotocol/clientCapabilities\":{},"
                       + "\"io.modelcontextprotocol/clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}}";
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        });

        Refusals(host).Should().ContainSingle().Which.Should().Contain(reason);
    }

    [Fact]
    public async Task A_notification_is_accepted()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(
            McpTestHost.Token(), """{"jsonrpc":"2.0","method":"notifications/initialized"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        Refusals(host).Should().BeEmpty();
    }

    [Fact]
    public async Task A_session_id_is_400_because_there_are_no_sessions()
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(
            McpTestHost.Token(), change: request => request.Headers.Add("Mcp-Session-Id", "marker-session"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain(" Reason=protocol_refused ").And.NotContain("marker");
    }

    [Fact]
    public async Task A_failure_inside_a_tool_is_answered_as_the_tools_own_error()
    {
        await using var host = await McpTestHost.StartAsync(
            replace: services => services.AddSingleton<IAssetValueReader>(new FailingValueReader()));

        var response = await host.PostAsync(
            McpTestHost.Token(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"assets_list"}}""");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"isError\":true");
        host.Logs.Entries.Should().Contain(e => e.Text.Contains("outcome=error", StringComparison.Ordinal));
        Refusals(host).Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    public async Task A_server_fault_before_the_message_is_handled_is_not_blamed_on_it(Type fault)
    {
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.Configure<HttpServerTransportOptions>(transport =>
                transport.ConfigureSessionOptions = (_, _, _) => throw Fault(fault)));

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        Refusals(host).Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_server_fault_while_a_message_is_handled_is_recorded_as_one(Type fault)
    {
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.Configure<McpServerOptions>(server =>
                server.Filters.Message.IncomingFilters.Add(_ => (_, _) => throw Fault(fault))));

        await host.PostAsync(McpTestHost.Token());

        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain("MCP server fault").And.Contain($"ErrorType={fault.Name} ");
        host.Logs.Entries.Single(e => e.Category.EndsWith("McpRefusalLog", StringComparison.Ordinal))
            .Level.Should().Be(LogLevel.Error);
    }

    private static Exception Fault(Type type) => (Exception)Activator.CreateInstance(type, "marker")!;

    [Fact]
    public async Task A_server_that_cannot_be_set_up_is_not_blamed_on_the_message()
    {
        var registry = new Mock<IAiToolRegistry>(MockBehavior.Strict);
        await using var host = await McpTestHost.StartAsync(
            replace: services => services.AddSingleton(registry.Object));

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        Refusals(host).Should().BeEmpty();
    }

    // Each fault carries "marker" where the reader's own error message would repeat it.
    private static void Spoil(HttpRequestMessage request, string fault)
    {
        // The newest protocol revision reads members of the message before it reaches the server.
        const string meta = """
            "_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28",
            "io.modelcontextprotocol/clientCapabilities":{},
            "io.modelcontextprotocol/clientInfo":{"name":"test","version":"1"}}
            """;
        var deep = new string('[', 70) + new string(']', 70);
        var (method, members, type) = fault switch
        {
            "another charset" => ("tools/list", "", "application/json; charset=utf-16"),
            "tool name is a number, older revision" => ("tools/call", "\"name\":5", "application/json"),
            "text that cannot be decoded" =>
                ("tools/call", "\"name\":\"assets_list\",\"arguments\":{\"marker\":\"\\ud800\"}", "application/json"),
            "params is not an object" => ("tools/list", "[1]", "application/json"),
            "nested deeper than 64 levels" => ("tools/list", "\"marker\":" + deep, "application/json"),
            "not JSON" => ("tools/list", "marker", "application/json"),
            "initialize without its members" => ("initialize", "", "application/json"),
            "unknown charset" => ("tools/list", "", "application/json; charset=marker-charset"),
            "tool name is a number" => ("tools/call", meta + ",\"name\":5", "application/json"),
            "tool name is an object" => ("tools/call", meta + ",\"name\":{}", "application/json"),
            "tool name is not UTF-8" => ("tools/call", meta + ",\"name\":\"marker\u00ff\"", "application/json"),
            "tool name twice" => ("tools/call", meta + ",\"name\":\"marker\",\"name\":\"marker\"", "application/json"),
            "another member twice" =>
                ("tools/call", meta + ",\"name\":\"assets_list\",\"marker\":1,\"marker\":2", "application/json"),
            _ => ("initialize", "\"protocolVersion\":5", "application/json"),
        };
        if (members.StartsWith(meta, StringComparison.Ordinal))
        {
            request.Headers.Remove("MCP-Protocol-Version");
            request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
            request.Headers.Add("Mcp-Method", method);
            request.Headers.Add("Mcp-Name", "assets_list");
        }

        var parameters = members.StartsWith('[') ? members : "{" + members + "}";
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        // Latin-1 keeps the one byte that is not UTF-8 as it is; the rest is ASCII.
        request.Content = new ByteArrayContent(Encoding.Latin1.GetBytes(body));
        request.Content.Headers.TryAddWithoutValidation("Content-Type", type);
    }

    // ------------------------------------------------------------------
    // What is written down about a refusal
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("host_not_allowed")]
    [InlineData("origin_not_allowed")]
    [InlineData("method_not_allowed")]
    [InlineData("no_token")]
    [InlineData("invalid_token")]
    [InlineData("signing_keys_unavailable")]
    [InlineData("issuer_mismatch")]
    [InlineData("not_a_user")]
    [InlineData("wrong_tenant")]
    [InlineData("unknown_client")]
    [InlineData("missing_scope")]
    [InlineData("rate_limited")]
    [InlineData("rate_limit_unavailable")]
    [InlineData("unsupported_media_type")]
    [InlineData("body_too_large")]
    [InlineData("not_one_message")]
    [InlineData("protocol_refused")]
    [InlineData("unknown_tool")]
    [InlineData("timed_out")]
    public async Task Every_refusal_records_its_fixed_reason_once(string reason)
    {
        await using var host = await StartRefusingAsync(reason);

        using var response = await SendRefusedAsync(host, reason);

        Refusals(host).Should().ContainSingle().Which.Should().Contain($" Reason={reason} ");
    }

    [Theory]
    [InlineData("missing_scope")]
    [InlineData("not_a_user")]
    [InlineData("wrong_tenant")]
    [InlineData("unknown_client")]
    [InlineData("rate_limited")]
    public async Task A_refusal_of_a_verified_token_names_the_caller_hash_and_the_client(string reason)
    {
        var user = Guid.NewGuid();
        var client = reason == "unknown_client" ? Guid.NewGuid().ToString() : McpTestHost.ClientId;
        var token = McpTestHost.Token(
            user,
            clientId: client,
            scope: reason == "missing_scope" ? "Assets.Write" : "Assets.Read",
            tokenType: reason == "not_a_user" ? "app" : null,
            tenant: reason == "wrong_tenant" ? Guid.NewGuid().ToString() : McpTestHost.TenantId);
        await using var host = await StartRefusingAsync(reason);
        if (reason == "rate_limited")
        {
            host.RateLimit.Decide = () => RateLimitDecision.RejectWindow(RateLimitWindow.Hour, TimeSpan.FromSeconds(1));
        }

        await host.PostAsync(token);

        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain($"CallerHash={CallerSubjectHasher.Hash(user.ToString())} ")
            .And.Contain($"ClientId={client} ")
            .And.NotContain(user.ToString());
    }

    [Fact]
    public async Task A_token_whose_signature_is_not_verified_names_nobody()
    {
        using var otherRsa = RSA.Create(2048);
        var otherKey = new RsaSecurityKey(otherRsa.ExportParameters(true)) { KeyId = "mcp-test-key" };
        var user = Guid.NewGuid();
        await using var host = await McpTestHost.StartAsync();

        await host.PostAsync(McpTestHost.Token(user, key: otherKey));

        Refusals(host).Should().ContainSingle().Which.Should()
            .NotContain(CallerSubjectHasher.Hash(user.ToString()))
            .And.NotContain(McpTestHost.ClientId).And.NotContain(user.ToString());
    }

    [Fact]
    public async Task Text_of_a_token_or_a_call_is_not_written_down_when_it_is_refused()
    {
        await using var host = await McpTestHost.StartAsync();

        await host.PostAsync(McpTestHost.Token(clientId: "Marker-client"));
        await host.PostAsync(
            McpTestHost.Token(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"Marker-tool"}}""");

        string.Join('\n', host.Logs.Entries.Select(e => e.Text)).Should().NotContain("Marker-");
        Refusals(host).Should().HaveCount(2).And.Contain(line => line.Contains("tool=unknown"));
    }

    [Fact]
    public async Task The_rate_limit_counters_count_MCP_calls()
    {
        var counted = new ConcurrentQueue<(string Instrument, string Outcome)>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, self) =>
            {
                if (instrument.Meter.Name == RateLimitTelemetry.SourceName) self.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            var values = tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value as string);
            if (values.GetValueOrDefault(RateLimitTelemetry.PolicyKindTag)
                == nameof(RateLimitPolicyKind.McpToolCalling))
            {
                counted.Enqueue((instrument.Name, values[RateLimitTelemetry.OutcomeTag]!));
            }
        });
        listener.Start();
        await using var host = await McpTestHost.StartAsync();

        await host.PostAsync(McpTestHost.Token());
        host.RateLimit.Decide = () => RateLimitDecision.RejectWindow(RateLimitWindow.Hour, TimeSpan.FromSeconds(9));
        await host.PostAsync(McpTestHost.Token());
        host.RateLimit.Decide = () => throw new IOException("store is down");
        await host.PostAsync(McpTestHost.Token());

        counted.Should().Equal(
            ("ratelimit.requests.allowed.count", RateLimitTelemetry.OutcomeAllowed),
            ("ratelimit.requests.rejected.count", RateLimitTelemetry.OutcomeRejected),
            ("ratelimit.requests.rejected.count", RateLimitTelemetry.OutcomeStoreError));
    }

    [Fact]
    public async Task Many_anonymous_refusals_are_all_counted_and_write_one_line_a_reason_in_an_interval()
    {
        var time = new ManualTime();
        var counted = new ConcurrentBag<(string Meter, string Reason)>();
        using var listener = ListenToAnonymousRefusals(counted);
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddSingleton<TimeProvider>(time));

        await Task.WhenAll(Enumerable.Range(0, 20).SelectMany(_ => new[]
        {
            host.PostAsync(token: null),
            host.PostAsync("marker-not-a-token"),
        }));

        Refusals(host).Should().HaveCount(2);
        counted.Select(c => c.Reason).Should().HaveCount(40).And.Contain(["no_token", "invalid_token"]);
        counted.Should().OnlyContain(c => ObservabilityDomains.All.Contains(c.Meter));

        time.Advance(TimeSpan.FromSeconds(59));
        await host.PostAsync(token: null);
        Refusals(host).Should().HaveCount(2);

        time.Advance(TimeSpan.FromSeconds(1));
        await host.PostAsync(token: null);

        Refusals(host).Should().HaveCount(3);
        Refusals(host)[^1].Should().Contain(" Reason=no_token ").And.Contain("NotLogged=20 ");
        counted.Should().HaveCount(42);
    }

    [Theory]
    [InlineData("Assets.Write", "")]
    [InlineData("Assets.Read", null)]
    public async Task Refusals_of_a_verified_token_each_write_their_line(string scope, string? objectId)
    {
        await using var host = await McpTestHost.StartAsync();
        var token = McpTestHost.Token(scope: scope, objectId: objectId);

        for (var i = 0; i < 5; i++)
        {
            await host.PostAsync(token);
        }

        Refusals(host).Should().HaveCount(5);
    }

    private static MeterListener ListenToAnonymousRefusals(ConcurrentBag<(string, string)> counted)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, published) =>
            {
                if (instrument.Name == "mcp.refusals.anonymous.count")
                {
                    published.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "reason")
                {
                    counted.Add((instrument.Meter.Name, (string)tag.Value!));
                }
            }
        });
        listener.Start();
        return listener;
    }

    private sealed class ManualTime : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref ticks);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    [Fact]
    public async Task The_test_host_listens_on_a_free_loopback_port()
    {
        await using var host = await McpTestHost.StartAsync();

        host.Address.Host.Should().Be("127.0.0.1");
        host.Address.Port.Should().NotBe(5000);
    }

    [Theory]
    [InlineData("kid", "[1]", "invalid_token")]
    [InlineData("x5t", "[1]", "invalid_token")]
    [InlineData("cty", "[1]", "invalid_token")]
    [InlineData("kid", "[null]", "token_check_failed")]
    [InlineData("x5t", "[null]", "token_check_failed")]
    [InlineData("cty", "[null]", "token_check_failed")]
    public async Task A_token_header_member_of_the_wrong_type_is_an_invalid_token(
        string member, string value, string reason)
    {
        await using var host = await McpTestHost.StartAsync();

        var response = await host.PostAsync(WithHeaderMember(McpTestHost.Token(), member, JsonNode.Parse(value)!));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Contain("error=\"invalid_token\"");
        Refusals(host).Should().ContainSingle().Which.Should().Contain($" Reason={reason} ");
        host.Logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task A_fault_while_a_token_is_checked_is_recorded_apart_from_a_bad_token()
    {
        var counted = new ConcurrentBag<(string Meter, string Reason)>();
        using var listener = ListenToAnonymousRefusals(counted);
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                McpServiceCollectionExtensions.SigningKeysKey,
                new StaticConfigurationManager<OpenIdConnectConfiguration>(DisposedKeyDiscovery())));

        var good = await host.PostAsync(McpTestHost.Token());
        var junk = await host.PostAsync("not-a-token");

        new[] { good, junk }.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Unauthorized);
        var lines = Refusals(host);
        lines.Should().HaveCount(2);
        lines.Should().ContainSingle(line => line.Contains(" Reason=token_check_failed ")
                                             && line.Contains(" ErrorType=ObjectDisposedException "));
        lines.Should().ContainSingle(line => line.Contains(" Reason=invalid_token "));
        counted.Select(refusal => refusal.Reason).Should().Contain(["token_check_failed", "invalid_token"]);
        host.Logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Error);
    }

    private static OpenIdConnectConfiguration DisposedKeyDiscovery()
    {
        var rsa = RSA.Create(2048);
        var discovery = new OpenIdConnectConfiguration { Issuer = McpTestHost.Issuer };
        discovery.SigningKeys.Add(new RsaSecurityKey(rsa) { KeyId = "mcp-test-key" });
        rsa.Dispose();
        return discovery;
    }

    [Fact]
    public async Task A_discovery_document_that_is_not_json_is_unavailable_signing_keys()
    {
        var documents = new UnreadableDocuments("marker");
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents)));

        var response = await host.PostAsync(McpTestHost.Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Refusals(host).Should().ContainSingle().Which.Should().Contain(" Reason=signing_keys_unavailable ");
    }

    [Fact]
    public async Task A_document_that_never_loaded_is_not_fetched_for_every_request()
    {
        var time = new ManualTime();
        var documents = new UnreadableDocuments("marker");
        await using var host = await McpTestHost.StartAsync(replace: services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents));
        });

        var together = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => host.PostAsync(McpTestHost.Token())));
        time.Advance(TimeSpan.FromSeconds(4));
        var after = await host.PostAsync(McpTestHost.Token());

        together.Append(after).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.ServiceUnavailable);
        documents.Fetches.Should().Be(1);
    }

    [Fact]
    public async Task A_first_load_that_failed_is_tried_again_after_a_few_seconds()
    {
        var time = new ManualTime();
        var keys = new Mock<IConfigurationManager<OpenIdConnectConfiguration>>();
        keys.SetupSequence(k => k.GetConfigurationAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The document could not be read."))
            .ReturnsAsync(McpTestHost.Discovery(McpTestHost.Issuer));
        await using var host = await McpTestHost.StartAsync(replace: services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, keys.Object);
        });

        var first = await host.PostAsync(McpTestHost.Token());
        var during = await host.PostAsync(McpTestHost.Token());
        time.Advance(TimeSpan.FromSeconds(5));
        var later = await host.PostAsync(McpTestHost.Token());

        first.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        during.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        later.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_first_load_outlives_the_request_that_asked_for_it()
    {
        var documents = new SlowDocuments();
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:TimeoutSeconds"] = "1",
            services => services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents)));

        var first = await host.PostAsync(McpTestHost.Token()).WaitAsync(Patience);
        documents.Answer();
        var second = await host.PostAsync(McpTestHost.Token()).WaitAsync(Patience);

        first.StatusCode.Should().Be(HttpStatusCode.GatewayTimeout);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        documents.Fetches.Should().Be(1);
    }

    [Fact]
    public async Task A_slow_load_that_fails_after_its_requests_gave_up_still_starts_the_pause()
    {
        var time = new ManualTime();
        var documents = new SlowDocuments();
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:TimeoutSeconds"] = "1",
            services =>
            {
                services.AddSingleton<TimeProvider>(time);
                services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents));
            });

        var givenUp = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => host.PostAsync(McpTestHost.Token()))).WaitAsync(Patience);
        documents.Fail();
        var during = await host.PostAsync(McpTestHost.Token()).WaitAsync(Patience);

        givenUp.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.GatewayTimeout);
        during.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        documents.Fetches.Should().Be(1);
    }

    [Fact]
    public async Task An_issuer_that_does_not_answer_is_given_up_on_within_the_time_of_a_request()
    {
        // Accepts the connection and says nothing, with the endpoint's own retriever asking it.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:MetadataAddress"] = $"https://127.0.0.1:{port}/openid-configuration",
            services => services.Remove(services.Last(
                service => service.ServiceType == typeof(IConfigurationManager<OpenIdConnectConfiguration>))));

        var response = await host.PostAsync(McpTestHost.Token()).WaitAsync(Patience);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Refusals(host).Should().ContainSingle().Which.Should().Contain(" Reason=signing_keys_unavailable ");
    }

    [Fact]
    public async Task Timeouts_before_a_token_is_verified_write_a_bounded_number_of_lines()
    {
        var keys = new Mock<IConfigurationManager<OpenIdConnectConfiguration>>();
        keys.Setup(k => k.GetConfigurationAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(async cancellationToken =>
            {
                await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
                throw new InvalidOperationException("The load was not stopped.");
            });
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:TimeoutSeconds"] = "1",
            services => services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, keys.Object));

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => host.PostAsync(McpTestHost.Token())));

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.GatewayTimeout);
        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain(" Reason=timed_out ").And.Contain("NotLogged=");
    }

    [Fact]
    public async Task A_timeout_while_the_body_of_a_verified_call_is_read_names_the_caller()
    {
        var user = Guid.NewGuid();
        await using var host = await McpTestHost.StartAsync(settings => settings["Mcp:TimeoutSeconds"] = "1");

        var response = await host.PostAsync(McpTestHost.Token(user), change: request =>
        {
            request.Content = new StalledContent();
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        });

        response.StatusCode.Should().Be(HttpStatusCode.GatewayTimeout);
        Refusals(host).Should().ContainSingle().Which.Should()
            .Contain(" Reason=timed_out ")
            .And.Contain($"CallerHash={CallerSubjectHasher.Hash(user.ToString())} ")
            .And.Contain($"ClientId={McpTestHost.ClientId} ");
    }

    public static TheoryData<string, string> UnreadableTokens()
    {
        static string Part(string text) => Base64UrlEncoder.Encode(text);
        return new TheoryData<string, string>
        {
            { "one part", "nonsense" },
            { "two parts", "nonsense.nonsense" },
            { "characters outside the alphabet", "!!!.???.###" },
            { "parts that are not JSON", $"{Part("nonsense")}.{Part("nonsense")}.sig" },
            { "a header that is not an object", $"{Part("[1]")}.{Part("{}")}.sig" },
            { "a payload that is not an object", $"{Part("{}")}.{Part("[1]")}.sig" },
            { "too long", new string('a', 17_000) + ".a.a" },
        };
    }

    [Theory]
    [MemberData(nameof(UnreadableTokens))]
    public async Task A_token_that_cannot_be_read_is_401_without_loading_the_keys(string why, string token)
    {
        var documents = new UnreadableDocuments("marker");
        await using var host = await McpTestHost.StartAsync(replace: services =>
            services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents)));

        var response = await host.PostAsync(token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, why);
        response.Headers.WwwAuthenticate.Single().Parameter.Should().Contain("error=\"invalid_token\"");
        Refusals(host).Should().ContainSingle().Which.Should().Contain(" Reason=invalid_token ");
        documents.Fetches.Should().Be(0);

        var readable = await host.PostAsync(McpTestHost.Token());

        readable.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        documents.Fetches.Should().Be(1);
    }

    [Fact]
    public async Task A_token_that_cannot_be_read_does_not_wait_for_slow_keys()
    {
        var documents = new SlowDocuments();
        await using var host = await McpTestHost.StartAsync(
            settings => settings["Mcp:TimeoutSeconds"] = "1",
            services => services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, Keys(documents)));

        var response = await host.PostAsync("nonsense").WaitAsync(Patience);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        documents.Fetches.Should().Be(0);
    }

    private static string WithHeaderMember(string token, string member, JsonNode value)
    {
        var parts = token.Split('.');
        var header = JsonNode.Parse(Base64UrlEncoder.Decode(parts[0]))!.AsObject();
        header[member] = value;
        return $"{Base64UrlEncoder.Encode(header.ToJsonString())}.{parts[1]}.{parts[2]}";
    }

    private static IConfigurationManager<OpenIdConnectConfiguration> Keys(IDocumentRetriever documents) =>
        new ConfigurationManager<OpenIdConnectConfiguration>(
            "https://issuer.example.test/v2.0/.well-known/openid-configuration",
            new OpenIdConnectConfigurationRetriever(),
            documents);

    private sealed class UnreadableDocuments(string document) : IDocumentRetriever
    {
        private int fetches;

        public int Fetches => fetches;

        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            Interlocked.Increment(ref fetches);
            return Task.FromResult(document);
        }
    }

    // Sends the start of a message and then nothing for longer than a call may take.
    private sealed class StalledContent : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync("{"u8.ToArray());
            await stream.FlushAsync();
            await Task.Delay(TimeSpan.FromSeconds(3));
            await stream.WriteAsync("}"u8.ToArray());
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    // Answers as the issuer does, once told to, and like the real first load does not listen for a cancel.
    private sealed class SlowDocuments : IDocumentRetriever
    {
        private const string KEYS_ADDRESS = "https://issuer.example.test/keys";

        private readonly TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int fetches;

        public int Fetches => fetches;

        public void Answer() => answered.TrySetResult();

        public void Fail() => answered.TrySetException(new IOException("The issuer did not answer."));

        public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            if (address == KEYS_ADDRESS)
            {
                return McpTestHost.KeySet();
            }

            Interlocked.Increment(ref fetches);
            await answered.Task;
            return JsonSerializer.Serialize(new { issuer = McpTestHost.Issuer, jwks_uri = KEYS_ADDRESS });
        }
    }

    private static List<string> Refusals(McpTestHost host) => host.Logs.Entries
        .Where(e => e.Category.EndsWith("McpRefusalLog", StringComparison.Ordinal))
        .Select(e => e.Text).ToList();

    private static Task<McpTestHost> StartRefusingAsync(string reason) => McpTestHost.StartAsync(
        settings =>
        {
            if (reason == "body_too_large") settings["Mcp:MaxRequestBodyBytes"] = "16";
            if (reason == "timed_out") settings["Mcp:TimeoutSeconds"] = "1";
        },
        services =>
        {
            if (reason is "issuer_mismatch" or "signing_keys_unavailable")
            {
                var keys = new Mock<IConfigurationManager<OpenIdConnectConfiguration>>();
                var answer = keys.Setup(k => k.GetConfigurationAsync(It.IsAny<CancellationToken>()));
                if (reason == "issuer_mismatch") answer.ReturnsAsync(McpTestHost.Discovery("https://other.example.test"));
                else answer.ThrowsAsync(new InvalidOperationException("The document could not be read."));
                services.AddKeyedSingleton(McpServiceCollectionExtensions.SigningKeysKey, keys.Object);
            }

            if (reason == "timed_out") services.AddSingleton<IAssetValueReader>(new SlowValueReader());
        });

    private static Task<HttpResponseMessage> SendRefusedAsync(McpTestHost host, string reason)
    {
        if (reason == "rate_limited")
        {
            host.RateLimit.Decide = () => RateLimitDecision.RejectWindow(RateLimitWindow.Minute, TimeSpan.FromSeconds(1));
        }

        if (reason == "rate_limit_unavailable")
        {
            host.RateLimit.Decide = () => throw new IOException("store is down");
        }

        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"assets_list"}}""";
        var good = McpTestHost.Token();
        return reason switch
        {
            "host_not_allowed" => host.PostAsync(good, change: r => r.Headers.Host = "other.example.test"),
            "origin_not_allowed" => host.PostAsync(good, change: r => r.Headers.Add("Origin", "null")),
            "method_not_allowed" => host.PostAsync(good, change: r => r.Method = HttpMethod.Put),
            "no_token" => host.PostAsync(token: null),
            "invalid_token" => host.PostAsync("nonsense"),
            "not_a_user" => host.PostAsync(McpTestHost.Token(tokenType: "app")),
            "wrong_tenant" => host.PostAsync(McpTestHost.Token(tenant: null)),
            "unknown_client" => host.PostAsync(McpTestHost.Token(clientId: "another-client")),
            "missing_scope" => host.PostAsync(McpTestHost.Token(scope: null)),
            "unsupported_media_type" => host.PostAsync(
                good, change: r => r.Content = new StringContent("hello", Encoding.UTF8, "text/plain")),
            "not_one_message" => host.PostAsync(good, "[]"),
            "protocol_refused" => host.PostAsync(good, change: r => r.Headers.Accept.Clear()),
            "unknown_tool" => host.PostAsync(
                good, """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"nothing"}}"""),
            "timed_out" => host.PostAsync(good, call),
            _ => host.PostAsync(good),
        };
    }

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static IConfiguration Configuration(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    /// <summary>Lets nobody through until <paramref name="expected"/> calls are waiting.</summary>
    private sealed class Gate(int expected)
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;

        public Task ArriveAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref arrived) == expected)
            {
                open.SetResult();
            }

            return open.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }
    }

    private sealed class GatedValueReader(IAssetValueReader inner, Gate gate) : IAssetValueReader
    {
        public async Task<AssetValuePage> GetOwnPageAsync(
            Guid userId, AssetType? type, int skip, int take, CancellationToken cancellationToken)
        {
            await gate.ArriveAsync(cancellationToken);
            return await inner.GetOwnPageAsync(userId, type, skip, take, cancellationToken);
        }

        public async Task<AssetSummary> GetOwnSummaryAsync(Guid userId, CancellationToken cancellationToken)
        {
            await gate.ArriveAsync(cancellationToken);
            return await inner.GetOwnSummaryAsync(userId, cancellationToken);
        }
    }

    /// <summary>A document without the token's key until a refresh is asked for.</summary>
    private sealed class RotatingKeys(OpenIdConnectConfiguration refreshed)
        : IConfigurationManager<OpenIdConnectConfiguration>
    {
        public bool Refreshed { get; private set; }

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) =>
            Task.FromResult(Refreshed
                ? refreshed
                : new OpenIdConnectConfiguration { Issuer = McpTestHost.Issuer });

        public void RequestRefresh() => Refreshed = true;
    }

    private sealed class FailingValueReader : IAssetValueReader
    {
        public Task<AssetValuePage> GetOwnPageAsync(
            Guid userId, AssetType? type, int skip, int take, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database could not be reached.");

        public Task<AssetSummary> GetOwnSummaryAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database could not be reached.");
    }

    private sealed class SlowValueReader : IAssetValueReader
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AssetValuePage> GetOwnPageAsync(
            Guid userId, AssetType? type, int skip, int take, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
                throw new InvalidOperationException("The call was not stopped.");
            }
            finally
            {
                Stopped.TrySetResult();
            }
        }

        public async Task<AssetSummary> GetOwnSummaryAsync(Guid userId, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
            throw new InvalidOperationException("The call was not stopped.");
        }
    }
}
