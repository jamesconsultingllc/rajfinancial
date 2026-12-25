using System.Net;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using RajFinancial.IntegrationTests.Support;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for pages of assets and for the summary.
/// </summary>
public partial class AssetSteps
{
    private const string ITEMS_PROPERTY = "items";
    private const string NEXT_CURSOR_PROPERTY = "nextCursor";

    [Given(@"I am authenticated as a new user")]
    public Task GivenIAmAuthenticatedAsANewUser() =>
        GivenIAmAuthenticatedAsUserWithRole($"{Guid.NewGuid():N}@rajfinancial.com", "Client");

    [Given(@"I have disposed of asset ""(.*)""")]
    public async Task GivenIHaveDisposedOfAsset(string name) => await MarkDisposedAsync(name);

    [When(@"I read every page of ""(.*)""")]
    public async Task WhenIReadEveryPageOf(string path)
    {
        var assets = new JsonArray();
        var separator = path.Contains('?') ? '&' : '?';
        string? cursor = null;
        do
        {
            await WhenISendAGetRequestTo(cursor is null ? path : $"{path}{separator}cursor={cursor}");
            response!.StatusCode.Should().Be(HttpStatusCode.OK, "every page should be readable, body: {0}", TruncateBody());
            var page = JsonNode.Parse(responseBody!)!;
            foreach (var asset in page[ITEMS_PROPERTY]!.AsArray())
                assets.Add(asset!.DeepClone());
            cursor = page[NEXT_CURSOR_PROPERTY]?.GetValue<string>();
        }
        while (cursor is not null);

        responseBody = new JsonObject { [ITEMS_PROPERTY] = assets }.ToJsonString();
    }

    [When(@"I request the next page of ""(.*)""")]
    public Task WhenIRequestTheNextPageOf(string path) =>
        WhenISendAGetRequestTo($"{path}&cursor={JsonNode.Parse(responseBody!)![NEXT_CURSOR_PROPERTY]!.GetValue<string>()}");

    [When(@"I change the last asset and request the next page of ""(.*)""")]
    public async Task WhenIChangeTheLastAssetAndRequestTheNextPageOf(string path)
    {
        var page = responseBody;
        var last = ListedAssets()[^1]!;
        lastCreatedAssetId = last["id"]!.GetValue<string>();
        lastVersion = last[VERSION_PROPERTY]!.GetValue<string>();
        await WhenIUpdateTheAssetWithThisBody(SAMPLE_UPDATE);
        response!.StatusCode.Should().Be(HttpStatusCode.OK, "setup: the change should succeed");

        responseBody = page;
        await WhenIRequestTheNextPageOf(path);
    }

    [Then(@"the assets should be ""(.*)"" in this order")]
    public void ThenTheAssetsShouldBeInThisOrder(string names) =>
        ListedAssets().Select(asset => asset!["name"]!.GetValue<string>()).Should().Equal(names.Split(", "));

    [Then(@"^there should be (a|no) next page$")]
    public void ThenThereShouldBeANextPage(string expected) =>
        (JsonNode.Parse(responseBody!)![NEXT_CURSOR_PROPERTY] is not null).Should().Be(expected == "a");

    [Then(@"the response should be this JSON:")]
    public void ThenTheResponseShouldBeThisJson(string expected) =>
        AssertSameJson(JsonNode.Parse(responseBody!), expected);

    private JsonArray ListedAssets() => JsonNode.Parse(responseBody!)![ITEMS_PROPERTY]!.AsArray();
}
