using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for disposing of an asset and restoring it.
/// </summary>
public partial class AssetSteps
{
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

    [Then(@"the response should be in the binary format")]
    public void ThenTheResponseShouldBeInTheBinaryFormat() =>
        response!.Content.Headers.ContentType!.MediaType.Should().Be(BINARY_FORMAT);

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
