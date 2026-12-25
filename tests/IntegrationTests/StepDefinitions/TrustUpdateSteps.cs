using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using MemoryPack;
using RajFinancial.IntegrationTests.Support;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Trust;
using RajFinancial.Shared.Entities;
using Reqnroll;

namespace RajFinancial.IntegrationTests.StepDefinitions;

/// <summary>Verifies Trust-specific PUT rules and persisted state through the entity API.</summary>
[Binding]
[Scope(Tag = "trust-update")]
public sealed class TrustUpdateSteps(FunctionsHostFixture fixture, TestAuthHelper auth)
{
    private const string Entities = "/api/entities";
    private const string UpdatedName = "Updated entity";
    private const string Json = "application/json";
    private const string Binary = "application/x-memorypack";
    private const string BearerScheme = "Bearer";
    private const string IdField = "id";
    private const string CodeField = "code";
    private const string DetailsField = "details";
    private const string ValidationFailed = "VALIDATION_FAILED";
    private const string Omitted = "omitted";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly TrustEntityMetadata Original = new()
    {
        CreationMethod = TrustCreationMethod.InterVivos, Category = TrustCategory.Revocable,
        Type = TrustType.Family, TaxStatus = TrustTaxStatus.NonGrantor
    };

    private string owner = null!;
    private EntityDetailDto before = null!;
    private UpdateEntityRequest update = null!;
    private (HttpStatusCode Status, JsonElement Body) result;
    private (HttpStatusCode Status, JsonElement Body) missing;

    [Given(@"^the update target is a (Trust|Business)$")]
    public async Task CreateTarget(EntityType type)
    {
        owner = await auth.GetUserTokenAsync("owner@rajfinancial.com");
        var storageId = Guid.NewGuid();
        var created = await Send(HttpMethod.Post, Entities, owner, JsonContent.Create(new CreateEntityRequest
        {
            Name = "Original entity", Type = type, StorageConnectionId = storageId,
            Trust = type == EntityType.Trust ? Original : null
        }));
        created.Status.Should().Be(HttpStatusCode.Created);
        before = await ReadTarget(created.Body.GetProperty(IdField).GetGuid());
        before.StorageConnectionId.Should().Be(storageId);
        before.Trust.Should().Be(type == EntityType.Trust ? Original : null);
    }

    [When(@"^the owner submits (.+) via (JSON|MemoryPack)$")]
    public async Task SubmitUpdate(string metadata, string format)
    {
        update = new UpdateEntityRequest
        {
            Name = UpdatedName, IsActive = false, StorageConnectionId = Guid.NewGuid(),
            Trust = metadata switch
            {
                "revocable testamentary" => Original with { CreationMethod = TrustCreationMethod.Testamentary },
                "undescribed other" => Original with { Type = TrustType.Other, OtherTypeDescription = " " },
                "grantor income" => Original with { TaxStatus = TrustTaxStatus.Grantor, IncomeTreatment = TrustIncomeTreatment.Simple },
                "valid testamentary" => Original with
                {
                    CreationMethod = TrustCreationMethod.Testamentary, Category = TrustCategory.Irrevocable
                },
                "described grantor" => Original with
                {
                    Type = TrustType.Other, OtherTypeDescription = "Custom trust", TaxStatus = TrustTaxStatus.Grantor
                },
                "non-grantor income" => Original with { IncomeTreatment = TrustIncomeTreatment.Simple },
                "null" or Omitted => null,
                _ => throw new ArgumentOutOfRangeException(nameof(metadata))
            }
        };
        var content = metadata == Omitted
            ? JsonContent.Create(new { update.Name, update.IsActive, update.StorageConnectionId })
            : Encode(update, format);
        result = await Send(HttpMethod.Put, $"{Entities}/{before.Id}", owner, content);
    }

    [When(@"^an unrelated advisor submits invalid Trust metadata via (JSON|MemoryPack) for the target and a missing entity$")]
    public async Task SubmitAsNonOwner(string format)
    {
        var advisor = await auth.GetAdvisorTokenAsync("other@rajfinancial.com");
        var invalid = new UpdateEntityRequest { Name = UpdatedName, Trust = Original with { Type = TrustType.Other } };
        result = await Send(HttpMethod.Put, $"{Entities}/{before.Id}", advisor, Encode(invalid, format));
        missing = await Send(HttpMethod.Put, $"{Entities}/{Guid.NewGuid()}", advisor, Encode(invalid, format));
    }

    [Then("both Trust updates return the same not-found code without validation details")]
    public void NotFound()
    {
        foreach (var response in new[] { result, missing })
        {
            response.Status.Should().Be(HttpStatusCode.NotFound);
            response.Body.GetProperty(CodeField).GetString().Should().Be(EntityErrorCodes.NotFound);
            response.Body.TryGetProperty(DetailsField, out _).Should().BeFalse();
        }
    }

    [Then("the stored update target is unchanged")]
    public async Task VerifyUnchanged()
    {
        var after = await ReadTarget(before.Id);
        after.Should().BeEquivalentTo(before);
    }

    [Then("the Trust update is rejected without changing stored data")]
    public async Task VerifyRejected()
    {
        using var scope = new AssertionScope();
        result.Status.Should().Be(HttpStatusCode.BadRequest);
        await VerifyUnchanged();
    }

    [Then("the Trust update reports the same validation errors as creation")]
    public async Task VerifyValidation()
    {
        var post = await Send(HttpMethod.Post, Entities, owner, JsonContent.Create(new CreateEntityRequest
        {
            Name = UpdatedName, Type = EntityType.Trust, Trust = update.Trust
        }));
        post.Status.Should().Be(HttpStatusCode.BadRequest);
        foreach (var response in new[] { result, post })
        {
            response.Body.GetProperty(CodeField).GetString().Should().Be(ValidationFailed);
            response.Body.GetProperty(DetailsField).GetProperty(nameof(update.Trust)).GetArrayLength().Should().Be(1);
        }
        result.Body.GetProperty(DetailsField).Deserialize<Dictionary<string, string[]>>()
            .Should().BeEquivalentTo(post.Body.GetProperty(DetailsField).Deserialize<Dictionary<string, string[]>>());
    }

    [Then(@"^the stored target has the new name and (updated|original) metadata$")]
    public async Task VerifySuccessfulUpdate(string expected)
    {
        result.Status.Should().Be(HttpStatusCode.OK);
        var after = await ReadTarget(before.Id);
        after.Name.Should().Be(UpdatedName);
        after.IsActive.Should().BeFalse();
        after.StorageConnectionId.Should().Be(update.StorageConnectionId);
        after.Trust.Should().Be(expected == "updated" ? update.Trust : before.Trust);
    }

    private static HttpContent Encode(UpdateEntityRequest request, string format) =>
        format == "MemoryPack"
            ? new ByteArrayContent(MemoryPackSerializer.Serialize(request))
            {
                Headers = { ContentType = new MediaTypeHeaderValue(Binary) }
            }
            : JsonContent.Create(request);

    private async Task<EntityDetailDto> ReadTarget(Guid id)
    {
        var response = await Send(HttpMethod.Get, $"{Entities}/{id}", owner);
        response.Status.Should().Be(HttpStatusCode.OK);
        return response.Body.Deserialize<EntityDetailDto>(Options)!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Send(
        HttpMethod method, string path, string token, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Json));
        // The version read at setup. A caller who cannot read the target gets the same answer with it.
        if (method == HttpMethod.Put)
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{before.Version}\"").Should().BeTrue();
        using var response = await fixture.Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }
}
