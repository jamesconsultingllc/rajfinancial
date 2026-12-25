using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using RajFinancial.IntegrationTests.Support;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>
///     Steps for asset metadata and protected values. Every identifier is synthetic.
/// </summary>
public partial class AssetSteps
{
    private const string BINARY_FORMAT = "application/x-memorypack";
    private const string FULL_GRANT = "a full grant";
    private const string READ_ONLY_GRANT = "a read-only grant";
    private const string SENSITIVE_PROPERTY = "sensitive";
    private const string METADATA_PROPERTY = "metadata";

    private Guid? seededGrantId;

    [Given(@"user ""(.*)"" has a bank account with the account number ""(.*)""")]
    public async Task GivenUserHasABankAccountWithTheAccountNumber(string email, string accountNumber)
    {
        authToken = await authHelper.GetTokenForRoleAsync(email, "Client");
        ownerUserId = TestClaimsBuilder.DeterministicUserId(email);
        await WhenICreateAnAssetWithTheSensitiveValue("BankAccount", "accountNumber", accountNumber);
        response!.StatusCode.Should().Be(HttpStatusCode.Created, "setup: creating the asset should succeed");
    }

    [Given(@"I have (.*) to the assets of ""(.*)""")]
    public async Task GivenIHaveAccessToTheAssetsOf(string access, string ownerEmail)
    {
        // Any authenticated request provisions the caller's profile, which the grant refers to.
        await WhenIReadEveryPageOf("/api/assets");

        if (access is not (FULL_GRANT or READ_ONLY_GRANT))
            return;

        var grantId = Guid.NewGuid();
        await using var connection = await OpenDatabaseAsync();
        await using var command = new SqlCommand(
            """
            INSERT INTO [DataAccessGrants]
                ([Id], [GrantorUserId], [GranteeUserId], [GranteeEmail], [AccessType], [Categories], [Status], [CreatedAt], [AcceptedAt], [UpdatedAt])
            SELECT @id, @owner, [Id], [Email], @access, '["assets"]', 'Active', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
            FROM [UserProfiles] WHERE [Id] = @grantee
            """,
            connection);
        command.Parameters.AddWithValue("@id", grantId);
        command.Parameters.AddWithValue("@access", access == FULL_GRANT ? "Full" : "Read");
        command.Parameters.AddWithValue("@owner", Guid.Parse(TestClaimsBuilder.DeterministicUserId(ownerEmail)));
        command.Parameters.AddWithValue("@grantee", Guid.Parse(TestClaimsBuilder.DeterministicUserId("other@rajfinancial.com")));
        (await command.ExecuteNonQueryAsync()).Should().Be(1, "the grantee's profile should exist");
        seededGrantId = grantId;
    }

    [AfterScenario]
    public async Task RemoveSeededGrantAsync()
    {
        if (seededGrantId is not { } grantId)
            return;

        await using var connection = await OpenDatabaseAsync();
        await using var command = new SqlCommand("DELETE FROM [DataAccessGrants] WHERE [Id] = @id", connection);
        command.Parameters.AddWithValue("@id", grantId);
        await command.ExecuteNonQueryAsync();
        seededGrantId = null;
    }

    [When(@"I create a ""(.*)"" asset with metadata (.*)")]
    public Task WhenICreateAnAssetWithMetadata(string type, string metadata) =>
        CreateAsync($$"""{"name":"Sample","type":"{{type}}","currentValue":1000,"metadata":{{metadata}}}""");

    [When(@"I create a ""(.*)"" asset with the (\w+) ""(.*)""")]
    public Task WhenICreateAnAssetWithTheSensitiveValue(string type, string field, string value) =>
        CreateAsync(JsonSerializer.Serialize(new
        {
            name = "Sample",
            type,
            currentValue = 1000,
            sensitive = new Dictionary<string, object> { [field] = new { op = "replace", value } }
        }));

    [When(@"I update the asset with this body:")]
    public Task WhenIUpdateTheAssetWithThisBody(string body) =>
        SendJsonAsync(HttpMethod.Put, $"/api/assets/{lastCreatedAssetId}", body);

    [When(@"I send the asset detail back as an update")]
    public async Task WhenISendTheAssetDetailBackAsAnUpdate()
    {
        await WhenIRequestTheAssetByItsId();
        await WhenIUpdateTheAssetWithThisBody(responseBody!);
    }

    [When(@"I request the asset by its ID in the binary format")]
    public async Task WhenIRequestTheAssetByItsIdInTheBinaryFormat()
    {
        // JsonClient sends Accept: application/json by default, so this header replaces it.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/assets/{lastCreatedAssetId}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(BINARY_FORMAT));
        SetAuthHeader(request);
        response = await client.SendAsync(request);
        responseBody = await response.Content.ReadAsStringAsync();
    }

    [Then(@"the response should contain the text ""(.*)""")]
    public void ThenTheResponseShouldContainTheText(string text) =>
        JsonDecoded(responseBody!).Should().Contain(text);

    [Then(@"the response should contain the metadata (.*)")]
    public void ThenTheResponseShouldContainTheMetadata(string metadata) =>
        AssertSameJson(FindAsset()[METADATA_PROPERTY], metadata);

    [Then(@"the asset detail should contain the metadata (.*)")]
    public async Task ThenTheAssetDetailShouldContainTheMetadata(string metadata)
    {
        await WhenIRequestTheAssetByItsId();
        ThenTheResponseShouldContainTheMetadata(metadata);
    }

    [Then(@"the asset list should contain the metadata (.*)")]
    public async Task ThenTheAssetListShouldContainTheMetadata(string metadata)
    {
        await WhenIReadEveryPageOf("/api/assets");
        ThenTheResponseShouldContainTheMetadata(metadata);
    }

    [Then(@"the (\w+) should be shown as ""(.*)""")]
    public void ThenTheSensitiveValueShouldBeShownAs(string field, string masked) =>
        AssertSameJson(FindAsset()[SENSITIVE_PROPERTY]![field], $$"""{"hasValue":true,"masked":"{{masked}}"}""");

    [Then(@"the (\w+) should have no value")]
    public void ThenTheSensitiveValueShouldHaveNoValue(string field) =>
        AssertSameJson(FindAsset()[SENSITIVE_PROPERTY]![field], """{"hasValue":false}""");

    [Then(@"the response should not contain the text ""(.*)""")]
    public void ThenTheResponseShouldNotContainTheText(string text) => responseBody.Should().NotContain(text);

    [Then(@"the stored (\w+) should be ""(.*)""")]
    public async Task ThenTheStoredValueShouldBe(string field, string expected)
    {
        await using var connection = await OpenDatabaseAsync();
        await using var command = new SqlCommand("SELECT [ProtectedValues] FROM [Assets] WHERE [Id] = @id", connection);
        command.Parameters.AddWithValue("@id", Guid.Parse(lastCreatedAssetId!));
        var stored = await command.ExecuteScalarAsync() as string;
        JsonNode.Parse(stored!)![field]!.GetValue<string>().Should().Be(expected);
    }

    /// <summary>JSON responses escape the mask character; binary responses do not.</summary>
    private static string JsonDecoded(string body) => body.Replace("\\u2022", "•", StringComparison.OrdinalIgnoreCase);

    private async Task CreateAsync(string body)
    {
        await SendJsonAsync(HttpMethod.Post, "/api/assets", body);
        if (response!.StatusCode == HttpStatusCode.Created)
            lastCreatedAssetId = JsonNode.Parse(responseBody!)!["id"]!.GetValue<string>();
    }

    private async Task SendJsonAsync(HttpMethod method, string path, string body)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        SetAuthHeader(request);
        await SendAsync(request);
    }

    /// <summary>The last created asset in the current response, which is one asset or a list.</summary>
    private JsonNode FindAsset()
    {
        var root = JsonNode.Parse(responseBody!)!;
        return root[ITEMS_PROPERTY] is JsonArray list
            ? list.Single(asset => asset!["id"]!.GetValue<string>() == lastCreatedAssetId)!
            : root;
    }

    private static void AssertSameJson(JsonNode? actual, string expected) =>
        JsonNode.DeepEquals(actual, JsonNode.Parse(expected)).Should().BeTrue(
            $"expected {expected} but got {actual?.ToJsonString() ?? "nothing"}");

    private async Task<SqlConnection> OpenDatabaseAsync()
    {
        var connectionString = fixture.Configuration.GetConnectionString("SqlConnectionString")
                               ?? throw new InvalidOperationException("SqlConnectionString not configured");
        EntityTestDataCleanup.EnsureConnectionStringIsNonProduction(connectionString);
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }
}
