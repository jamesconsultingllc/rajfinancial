using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for disposing of an asset and restoring it.
/// </summary>
public partial class AssetSteps
{
    /// <summary>
    ///     The host setting that lets a local Development host answer in the binary format. The test configuration
    ///     must carry the host's value, as <see cref="McpEndpointSteps" /> does for its setting.
    /// </summary>
    private const string PREFER_MEMORYPACK_SETTING = "Serialization:PreferMemoryPackInDevelopment";

    /// <summary>
    ///     A deployed host must answer in the binary format. A local host runs in Development (the fixture refuses one
    ///     that does not) and must answer in JSON unless it opted in.
    /// </summary>
    private bool HostAnswersInBinaryFormat =>
        !fixture.IsLocal
        || (bool.TryParse(fixture.Configuration[PREFER_MEMORYPACK_SETTING], out var preferred) && preferred);

    [Given(@"I have created an asset that was purchased on ""(.*)""")]
    public async Task GivenIHaveCreatedAnAssetThatWasPurchasedOn(string date)
    {
        await SendJsonAsync(HttpMethod.Post, "/api/assets", $$"""{"name":"Sample","type":"Vehicle","currentValue":1000,"purchaseDate":"{{date}}"}""");
        lastCreatedAssetId = JsonNode.Parse(responseBody!)!["id"]!.GetValue<string>();
    }

    [When(@"I dispose of the asset with this body: (.*)")]
    public async Task WhenIDisposeOfTheAssetWithThisBody(string body)
    {
        using var request = NewChange("dispose", $"\"{lastVersion}\"", body);
        await SendAsync(request);
    }

    [When(@"I dispose of the asset and ask for the binary format")]
    public async Task WhenIDisposeOfTheAssetAndAskForTheBinaryFormat()
    {
        using var request = NewChange("dispose", $"\"{lastVersion}\"", SAMPLE_DISPOSAL);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(BINARY_FORMAT));
        response = await client.SendAsync(request);
        responseBody = await response.Content.ReadAsStringAsync();
    }

    [Then(@"the response should be in the binary format, or in JSON from a local host that has not opted in")]
    public void ThenTheResponseShouldBeInTheBinaryFormatOrInJsonFromALocalHost() =>
        (response!.Content.Headers.ContentType?.MediaType).Should().Be(
            HostAnswersInBinaryFormat ? BINARY_FORMAT : MediaTypeNames.Application.Json,
            "the host is {0} and {1} is {2} in the test configuration, which must match a local host",
            fixture.IsLocal ? "local" : "deployed",
            PREFER_MEMORYPACK_SETTING,
            fixture.Configuration[PREFER_MEMORYPACK_SETTING] ?? "unset");

    [Then(@"the asset should be disposed on ""(.*)"" for (.*) with the note ""(.*)""")]
    public void ThenTheAssetShouldBeDisposed(string date, double price, string note)
    {
        var asset = JsonNode.Parse(responseBody!)!;
        asset["isDisposed"]!.GetValue<bool>().Should().BeTrue();
        asset["disposalDate"]!.GetValue<DateTimeOffset>().UtcDateTime.ToString("yyyy-MM-dd").Should().Be(date);
        asset["disposalPrice"]!.GetValue<double>().Should().Be(price);
        asset["disposalNotes"]!.GetValue<string>().Should().Be(note);
    }

    [Then(@"the asset should be active without details of a disposal")]
    public void ThenTheAssetShouldBeActive()
    {
        var asset = JsonNode.Parse(responseBody!)!;
        asset["isDisposed"]!.GetValue<bool>().Should().BeFalse();
        foreach (var name in new[] { "disposalDate", "disposalPrice", "disposalNotes" })
            asset[name].Should().BeNull();
    }
}
