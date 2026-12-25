using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text;
using AwesomeAssertions;
using RajFinancial.IntegrationTests.Support;
using Reqnroll;
using Reqnroll.UnitTestProvider;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     The MCP routes over HTTP on a running host. Whether that host has the endpoint switched on is
///     read from the test configuration (<c>Mcp:Enabled</c>), which must match the host's.
/// </summary>
[Binding]
public sealed class McpEndpointSteps(
    FunctionsHostFixture fixture, TestAuthHelper authHelper, IUnitTestRuntimeProvider testRuntime)
{
    private const string ENABLED_SETTING = "Mcp:Enabled";
    private const string TOOLS_LIST = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    private HttpResponseMessage? response;
    private byte[] body = [];

    private bool HostHasEndpointOn =>
        bool.TryParse(fixture.Configuration[ENABLED_SETTING], out var enabled) && enabled;

    [Given("the MCP endpoint is switched off")]
    public void GivenTheEndpointIsOff()
    {
        if (HostHasEndpointOn)
        {
            testRuntime.TestIgnore($"Needs a host with the MCP endpoint off; {ENABLED_SETTING} is true.");
        }
    }

    [Given("the MCP endpoint is switched on")]
    public void GivenTheEndpointIsOn()
    {
        if (!HostHasEndpointOn)
        {
            testRuntime.TestIgnore($"Needs a host with the MCP endpoint on; {ENABLED_SETTING} is not true.");
        }
    }

    [When("I send a {string} request to the MCP route {string} with no token")]
    public Task WhenISendWithoutAToken(string method, string path) => SendAsync(method, path, token: null);

    [When("I send a {string} request to the MCP route {string} with a user token")]
    public async Task WhenISendWithAUserToken(string method, string path) =>
        await SendAsync(method, path, await authHelper.GetUserTokenAsync());

    [Then("the MCP response status should be {int}")]
    public void ThenTheStatusShouldBe(int status) => ((int)response!.StatusCode).Should().Be(status);

    [Then("the MCP response body should be empty")]
    public void ThenTheBodyShouldBeEmpty() => body.Should().BeEmpty();

    [Then("the MCP response should carry no challenge")]
    public void ThenThereShouldBeNoChallenge() => response!.Headers.WwwAuthenticate.Should().BeEmpty();

    [Then("the MCP response challenge should name the resource metadata")]
    public void ThenTheChallengeShouldNameTheMetadata()
    {
        var challenge = response!.Headers.WwwAuthenticate.Should().ContainSingle().Which;
        challenge.Scheme.Should().Be("Bearer");
        challenge.Parameter.Should().Contain("resource_metadata=")
            .And.Contain("/api/mcp/.well-known/oauth-protected-resource");
    }

    private async Task SendAsync(string method, string path, string? token)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (request.Method == HttpMethod.Post)
        {
            request.Content = new StringContent(TOOLS_LIST, Encoding.UTF8, MediaTypeNames.Application.Json);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        response = await fixture.Client.SendAsync(request);
        body = await response.Content.ReadAsByteArrayAsync();
    }
}
