using System.Net.Mime;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;

namespace RajFinancial.IntegrationTests.Support;

public class FunctionsHostFixtureTests
{
    [Fact]
    public void Only_the_JSON_client_asks_for_JSON()
    {
        var fixture = new FunctionsHostFixture(new ConfigurationBuilder().Build());

        fixture.JsonClient.DefaultRequestHeaders.Accept.Should().ContainSingle()
            .Which.MediaType.Should().Be(MediaTypeNames.Application.Json);
        fixture.JsonClient.BaseAddress.Should().Be(fixture.Client.BaseAddress);
        // Scenarios that omit Accept rely on this client adding nothing.
        fixture.Client.DefaultRequestHeaders.Accept.Should().BeEmpty();
    }
}
