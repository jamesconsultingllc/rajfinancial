using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using RajFinancial.IntegrationTests.Support;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.HealthContract;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

[Binding]
[Scope(Tag = "entity-required-types")]
public sealed class EntityRequiredTypesSteps(FunctionsHostFixture fixture, TestAuthHelper auth) : IDisposable
{
    private const string Entities = "/api/entities";
    private const string Bearer = "Bearer";
    private const string MemoryPackContentType = "application/x-memorypack";
    private const string ValidationFailed = "VALIDATION_FAILED";
    private readonly HttpClient client = CreateLocalClient(fixture);
    private readonly Guid ownerId = Guid.NewGuid();
    private readonly Guid contactId = Guid.NewGuid();
    private Guid? businessId;
    private JsonElement before;
    private HttpStatusCode status;
    private JsonElement error;
    private string BusinessPath => $"{Entities}/{businessId}";

    private static HttpClient CreateLocalClient(FunctionsHostFixture host)
    {
        var endpoint = new Uri(host.BaseUrl);
        if (!host.IsLocal || endpoint.Scheme != Uri.UriSchemeHttps || !endpoint.IsLoopback)
            throw new InvalidOperationException("Required-type scenarios require a local HTTPS Functions host.");

        // Pin the connection to loopback, including probes and contact seeding. Core Tools
        // supplies a self-signed localhost certificate which may not be in the trust store.
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, _, chain, errors) =>
                errors == SslPolicyErrors.None ||
                (errors == SslPolicyErrors.RemoteCertificateChainErrors &&
                 chain?.ChainStatus is [{ Status: X509ChainStatusFlags.UntrustedRoot }])
        };
        return new HttpClient(handler)
        {
            BaseAddress = new UriBuilder(Uri.UriSchemeHttps, IPAddress.Loopback.ToString(), endpoint.Port).Uri,
            DefaultRequestHeaders = { Host = $"localhost:{endpoint.Port}" }
        };
    }

    [Given("the API is running")]
    public async Task VerifyHostAsync()
    {
        var ready = await client.GetFromJsonAsync<JsonElement>("/api/health/ready");
        var check = ready.GetProperty("checks").EnumerateArray().Single(item =>
            item.GetProperty("name").GetString() == HealthCheckContract.AuthValidatorCheckName);
        check.GetProperty("data").GetProperty(HealthCheckContract.AuthValidatorDataKey).GetString()
            .Should().Be(HealthCheckContract.AuthValidatorUnsignedLocal);
    }

    [Given("I am authenticated as an entity owner")]
    public async Task AuthenticateAsync()
    {
        var token = await auth.GetUserTokenAsync($"owner-{ownerId:N}@example.com", ownerId.ToString());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(Bearer, token);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    [Given("I own a business and a contact for role validation")]
    public async Task CreateBusinessAsync()
    {
        var business = new CreateEntityRequest { Name = $"Business {Guid.NewGuid():N}", Type = EntityType.Business };
        using var response = await client.PostAsJsonAsync(Entities, business);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        businessId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Keep failed setup diagnostics status-only; the shared helper includes the response body.
        using var seed = new HttpRequestMessage(HttpMethod.Post, "/api/testing/seed-contact")
        {
            Content = JsonContent.Create(new { contactId, userId = ownerId })
        };
        seed.Headers.Authorization = new AuthenticationHeaderValue(Bearer, await auth.GetAdminTokenAsync());
        using var seeded = await client.SendAsync(seed);
        seeded.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [When(@"^I submit an entity with (.*) type$")]
    public Task SubmitEntityAsync(string input)
    {
        var entity = new CreateEntityRequest { Name = $"Entity {Guid.NewGuid():N}" };
        return SubmitAsync(input, entity, new { entity.Name });
    }

    [When(@"^I submit a role with (.*) type$")]
    public Task SubmitRoleAsync(string input) =>
        SubmitAsync(input, new CreateEntityRoleRequest { ContactId = contactId }, new { contactId });

    [Then($"I receive a 400 {ValidationFailed} error for {{string}}")]
    public void CheckRequiredField(string field)
    {
        status.Should().Be(HttpStatusCode.BadRequest);
        error.GetProperty("code").GetString().Should().Be(ValidationFailed);
        var detail = error.GetProperty("details").EnumerateObject().Should().ContainSingle().Which;
        detail.Name.Should().Be(field);
        detail.Value.EnumerateArray().Should().ContainSingle().Which.GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Then("the entity list is unchanged")]
    [Then("the business and its roles are unchanged")]
    public async Task CheckSnapshotAsync() =>
        JsonElement.DeepEquals(before, await SnapshotAsync()).Should().BeTrue();

    [AfterScenario]
    public async Task DeleteCreatedBusinessAsync()
    {
        if (businessId is null) return;

        var current = await client.GetFromJsonAsync<JsonElement>(BusinessPath);
        using var request = new HttpRequestMessage(HttpMethod.Delete, BusinessPath);
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{current.GetProperty("version").GetString()}\"").Should().BeTrue();
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private async Task SubmitAsync<T>(string input, T request, object omitted)
    {
        before = await SnapshotAsync();
        using HttpContent content = input switch
        {
            "omitted JSON" => JsonContent.Create(omitted),
            "null JSON" => JsonContent.Create(request),
            "null MemoryPack" => new ByteArrayContent(MemoryPackSerializer.Serialize(request))
            {
                Headers = { ContentType = new MediaTypeHeaderValue(MemoryPackContentType) }
            },
            _ => throw new ArgumentOutOfRangeException(nameof(input))
        };

        var path = businessId.HasValue ? $"{BusinessPath}/roles" : Entities;
        using var response = await client.PostAsync(path, content);
        status = response.StatusCode;
        error = await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> SnapshotAsync()
    {
        var snapshot = await client.GetFromJsonAsync<JsonElement>(businessId.HasValue ? BusinessPath : Entities);
        var items = businessId.HasValue ? snapshot.GetProperty("roles") : snapshot;
        items.ValueKind.Should().Be(JsonValueKind.Array);
        return snapshot;
    }

    public void Dispose() => client.Dispose();
}
