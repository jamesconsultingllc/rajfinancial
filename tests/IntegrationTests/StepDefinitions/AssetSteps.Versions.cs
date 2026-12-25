using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for asset versions. Every change sends the version of the last asset response, as the
///     website does, unless a step says otherwise.
/// </summary>
public partial class AssetSteps
{
    private const string IF_MATCH = "If-Match";
    private const string UNUSED_VERSION = "0000000000000001";
    private const string VERSION_PROPERTY = "version";
    private const string SAMPLE_UPDATE = """{"name":"Sample","type":"BankAccount","currentValue":3000}""";
    private const string SAMPLE_DISPOSAL = """{"disposalDate":"2026-02-01T00:00:00Z","disposalPrice":2500,"disposalNotes":"Sample note"}""";
    private const string DEPRECIABLE_UPDATE =
        """{"name":"Sample","type":"Vehicle","currentValue":3000,"depreciationMethod":"StraightLine","usefulLifeMonths":60,"salvageValue":10}""";

    private string lastVersion = UNUSED_VERSION;
    private DateTimeOffset? storedCreatedAt;

    [Given(@"the asset has changed since I read it")]
    public async Task GivenTheAssetHasChangedSinceIReadIt()
    {
        var readVersion = lastVersion;
        await WhenIUpdateTheAssetWithThisBody(SAMPLE_UPDATE);
        response!.StatusCode.Should().Be(HttpStatusCode.OK, "setup: the other change should succeed");
        lastVersion = readVersion;
    }

    [When(@"^I (update|delete|dispose|restore) the asset without a version$")]
    public Task WhenIChangeTheAssetWithoutAVersion(string change) => SendChangeAsync(change, ifMatch: null);

    [When(@"^I (update|delete|dispose|restore) the asset with the If-Match value (.*)$")]
    public Task WhenIChangeTheAssetWithTheIfMatchValue(string change, string ifMatch) => SendChangeAsync(change, ifMatch);

    [When(@"^I (update|delete|dispose|restore) the asset$")]
    public Task WhenIChangeTheAsset(string change) => SendChangeAsync(change, $"\"{lastVersion}\"");

    [When(@"^I make the asset (depreciable|not depreciable)$")]
    public async Task WhenIMakeTheAssetDepreciable(string target)
    {
        storedCreatedAt ??= (await ReadStoredAssetAsync()).CreatedAt;
        await WhenIUpdateTheAssetWithThisBody(target == "depreciable" ? DEPRECIABLE_UPDATE : SAMPLE_UPDATE);
    }

    [Then(@"only one of (\d+) changes sent at once with the same version should succeed")]
    public async Task ThenOnlyOneOfTheChangesShouldSucceed(int count)
    {
        var changes = Enumerable.Range(0, count).Select(async i =>
        {
            // Updates, updates that also change the type, and disposals take part.
            using var request = (i % 3) switch
            {
                0 => NewChange("update", $"\"{lastVersion}\"", SAMPLE_UPDATE),
                1 => NewChange("update", $"\"{lastVersion}\"", DEPRECIABLE_UPDATE),
                _ => NewChange("dispose", $"\"{lastVersion}\"", SAMPLE_DISPOSAL)
            };
            using var answer = await client.SendAsync(request);
            return (answer.StatusCode, Body: await answer.Content.ReadAsStringAsync());
        });

        var answers = await Task.WhenAll(changes);

        answers.Count(a => a.StatusCode == HttpStatusCode.OK).Should().Be(1);
        answers.Where(a => a.StatusCode != HttpStatusCode.OK).Should().OnlyContain(a =>
            a.StatusCode == HttpStatusCode.PreconditionFailed && a.Body.Contains("ASSET_VERSION_STALE"));
    }

    [Then(@"the response should carry the version as its entity tag")]
    public void ThenTheResponseShouldCarryTheVersionAsItsEntityTag()
    {
        response!.Headers.ETag.Should().NotBeNull($"the headers are {response.Headers}; the body is {TruncateBody()}");
        response.Headers.ETag!.ToString().Should().Be(
            $"\"{JsonNode.Parse(responseBody!)![VERSION_PROPERTY]!.GetValue<string>()}\"");
    }

    [Then(@"the stored asset should be the same row of the kind ""(.*)""")]
    public async Task ThenTheStoredAssetShouldBeTheSameRow(string kind)
    {
        var stored = await ReadStoredAssetAsync();
        stored.Kind.Should().Be(kind);
        stored.CreatedAt.Should().Be(storedCreatedAt);
        stored.HasDepreciationDetails.Should().Be(kind == "DepreciableAsset");
    }

    private async Task SendChangeAsync(string change, string? ifMatch)
    {
        using var request = NewChange(change, ifMatch, change == "dispose" ? SAMPLE_DISPOSAL : SAMPLE_UPDATE);
        await SendAsync(request);
    }

    private HttpRequestMessage NewChange(string change, string? ifMatch, string body)
    {
        var path = $"/api/assets/{lastCreatedAssetId}";
        var request = change switch
        {
            "update" => new HttpRequestMessage(HttpMethod.Put, path),
            "delete" => new HttpRequestMessage(HttpMethod.Delete, path),
            _ => new HttpRequestMessage(HttpMethod.Post, $"{path}/{change}")
        };
        if (change is "update" or "dispose")
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        SetAuthHeader(request);

        // SetAuthHeader adds the last version; these steps choose their own.
        request.Headers.Remove(IF_MATCH);
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation(IF_MATCH, ifMatch).Should().BeTrue();
        return request;
    }

    private async Task SendAsync(HttpRequestMessage request)
    {
        response = await client.SendAsync(request);
        responseBody = await response.Content.ReadAsStringAsync();
        RememberVersion(responseBody);
    }

    private void RememberVersion(string body)
    {
        if (body.StartsWith('{') && JsonNode.Parse(body)![VERSION_PROPERTY] is { } version)
            lastVersion = version.GetValue<string>();
    }

    private async Task<(string Kind, DateTimeOffset CreatedAt, bool HasDepreciationDetails)> ReadStoredAssetAsync()
    {
        await using var connection = await OpenDatabaseAsync();
        await using var command = new SqlCommand(
            """
            SELECT [AssetDiscriminator], [CreatedAt],
                   CAST(IIF([UsefulLifeMonths] IS NULL AND [SalvageValue] IS NULL, 0, 1) AS bit)
            FROM [Assets] WHERE [Id] = @id
            """,
            connection);
        command.Parameters.AddWithValue("@id", Guid.Parse(lastCreatedAssetId!));
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue("the asset row should still exist");
        return (reader.GetString(0), reader.GetDateTimeOffset(1), reader.GetBoolean(2));
    }
}
