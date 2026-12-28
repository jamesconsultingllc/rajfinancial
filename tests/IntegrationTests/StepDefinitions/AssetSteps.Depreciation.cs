using System.Globalization;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for the depreciation schedule of an asset.
/// </summary>
public partial class AssetSteps
{
    [Given(@"I have created a ""(.*)"" vehicle bought for (.*) on ""(.*)"" with a salvage value of (.*) over (.*) months")]
    public async Task GivenIHaveCreatedADepreciableVehicle(string method, decimal price, string date, decimal salvage, int months)
    {
        await SendJsonAsync(HttpMethod.Post, "/api/assets", string.Create(CultureInfo.InvariantCulture,
            $$"""{"name":"Sample","type":"Vehicle","currentValue":1,"purchasePrice":{{price}},"purchaseDate":"{{date}}","depreciationMethod":"{{method}}","salvageValue":{{salvage}},"usefulLifeMonths":{{months}}}"""));
        lastCreatedAssetId = JsonNode.Parse(responseBody!)!["id"]!.GetValue<string>();
    }

    [When(@"I request the depreciation schedule of the asset")]
    public Task WhenIRequestTheDepreciationScheduleOfTheAsset() =>
        WhenISendAGetRequestTo($"/api/assets/{lastCreatedAssetId}/depreciation");

    [Then(@"the depreciation schedule should be:")]
    public void ThenTheDepreciationScheduleShouldBe(Table table)
    {
        var years = JsonNode.Parse(responseBody!)!["years"]!.AsArray().Select(year => (
            year!["year"]!.GetValue<int>(),
            year["months"]!.GetValue<int>(),
            year["depreciation"]!.GetValue<decimal>(),
            year["closingBookValue"]!.GetValue<decimal>()));

        years.Should().Equal(table.Rows.Select(row => (
            int.Parse(row["year"], CultureInfo.InvariantCulture),
            int.Parse(row["months"], CultureInfo.InvariantCulture),
            decimal.Parse(row["depreciation"], CultureInfo.InvariantCulture),
            decimal.Parse(row["closing book value"], CultureInfo.InvariantCulture))));
    }
}
