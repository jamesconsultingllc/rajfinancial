using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using MemoryPack;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Api.Validators.Entities;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Business;
using RajFinancial.Shared.Contracts.Entities.Trust;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using Service = RajFinancial.Api.Services.EntityService.EntityService;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>AB#1321: an EIN is stored, changed and returned as a protected value.</summary>
public sealed class EntitySensitiveValueTests : IDisposable
{
    private const string EIN = "12-3456789";
    private const string DIGITS = "123456789";
    private const string MASKED = "••••6789";

    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Grantee = Guid.NewGuid();
    private static readonly Guid Administrator = Guid.NewGuid();
    private static readonly Guid Stranger = Guid.NewGuid();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ApplicationDbContext db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private readonly Service service;

    public EntitySensitiveValueTests()
    {
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(a => a.CheckAccessAsync(It.IsAny<Guid>(), Owner, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Deny());
        foreach (var (caller, reason) in new[]
                 {
                     (Owner, AccessDecisionReason.ResourceOwner),
                     (Grantee, AccessDecisionReason.DataAccessGrant),
                     (Administrator, AccessDecisionReason.Administrator),
                 })
        {
            auth.Setup(a => a.CheckAccessAsync(caller, Owner, DataCategories.Entities, It.IsAny<AccessType>()))
                .ReturnsAsync(AccessDecision.Grant(reason, AccessType.Full));
        }

        service = new Service(db, auth.Object, Mock.Of<IContactResolver>(),
            new EntitySensitiveValues(new UnencryptedSensitiveValueProtector()), NullLogger<Service>.Instance);
    }

    public void Dispose() => db.Dispose();

    public static TheoryData<Guid> Readers() => new(Owner, Grantee, Administrator);

    [Theory]
    [MemberData(nameof(Readers))]
    public async Task Every_reader_gets_the_EIN_masked_in_both_formats(Guid reader)
    {
        var created = await CreateAsync(EntityType.Business);

        var detail = await service.GetEntityByIdAsync(reader, created.Id);
        var list = await service.GetEntitiesAsync(reader, Owner);

        foreach (var sensitive in new[] { created.Sensitive, detail.Sensitive, list.Single().Sensitive })
            sensitive.Ein.Should().BeEquivalentTo(new SensitiveValueDto { HasValue = true, Masked = MASKED });
        foreach (var text in Payloads(created, detail, list.ToArray()))
            text.Should().NotContain(EIN).And.NotContain(DIGITS);
    }

    [Fact]
    public async Task A_stranger_gets_an_error_without_the_EIN()
    {
        var created = await CreateAsync(EntityType.Business);

        var read = () => service.GetEntityByIdAsync(Stranger, created.Id);
        var list = () => service.GetEntitiesAsync(Stranger, Owner);

        (await read.Should().ThrowAsync<NotFoundException>()).Which.ToString().Should().NotContain(DIGITS);
        await list.Should().ThrowAsync<System.Exception>();
    }

    [Theory]
    [InlineData(EntityType.Business, EIN)]
    [InlineData(EntityType.Trust, DIGITS)]
    public async Task A_new_EIN_is_stored_outside_the_metadata(EntityType type, string sent)
    {
        var created = await CreateAsync(type, sent);

        var stored = await db.Entities.AsNoTracking().SingleAsync(e => e.Id == created.Id);

        stored.ProtectedValues.Should().Be($$"""{"ein":"{{EIN}}"}""");
        stored.ProtectedValueSuffixes.Should().Be("""{"ein":"6789"}""");
        (stored.Business?.RetiredEin ?? stored.Trust?.RetiredEin).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(SensitiveFieldOperation.Keep)]
    public async Task An_update_without_a_change_keeps_the_EIN(SensitiveFieldOperation? op)
    {
        var created = await CreateAsync(EntityType.Business);

        var updated = await service.UpdateEntityAsync(Owner, created.Id, new UpdateEntityRequest
        {
            Name = "Renamed",
            Business = new BusinessEntityMetadata { Industry = "Changed" },
            Sensitive = op is null ? null : new EntitySensitiveChanges { Ein = new SensitiveFieldChange() },
        }, db.EntityVersion(created.Id));

        updated.Sensitive.Ein.Masked.Should().Be(MASKED);
        (await StoredAsync(created.Id)).Should().Contain(EIN);
    }

    [Fact]
    public async Task A_client_that_sends_back_what_it_received_keeps_the_EIN()
    {
        var created = await CreateAsync(EntityType.Trust);
        var detail = await service.GetEntityByIdAsync(Owner, created.Id);

        var echoed = JsonSerializer.Deserialize<UpdateEntityRequest>(JsonSerializer.Serialize(detail, Json), Json)!;
        new UpdateEntityRequestValidator().Validate(echoed).IsValid.Should().BeTrue();
        await service.UpdateEntityAsync(Owner, created.Id, echoed, db.EntityVersion(created.Id));

        (await StoredAsync(created.Id)).Should().Contain(EIN);
    }

    [Fact]
    public async Task Replace_and_clear_change_the_EIN()
    {
        var created = await CreateAsync(EntityType.Business);

        var replaced = await ChangeAsync(created.Id, SensitiveFieldOperation.Replace, "98-7654321");
        replaced.Sensitive.Ein.Masked.Should().Be("••••4321");

        var cleared = await ChangeAsync(created.Id, SensitiveFieldOperation.Clear, null);
        cleared.Sensitive.Ein.HasValue.Should().BeFalse();
        (await StoredAsync(created.Id)).Should().BeNull();
    }

    [Fact]
    public async Task A_personal_entity_cannot_hold_an_EIN()
    {
        var create = () => CreateAsync(EntityType.Personal);

        var error = (await create.Should().ThrowAsync<ValidationException>()).Which;
        error.ToString().Should().NotContain(DIGITS);
    }

    public static TheoryData<string, string> RefusedBodies() => new()
    {
        { "retired business ein", """{"name":"Sample","type":"Business","business":{"ein":"<ein>"}}""" },
        { "retired trust ein", """{"name":"Sample","type":"Trust","trust":{"EIN":"<ein>"}}""" },
        { "masked value", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace","value":"<masked>"}}}""" },
        { "wrong form", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace","value":"123456789-0"}}}""" },
        { "ein at the top level", """{"name":"Sample","type":"Business","ein":"<ein>"}""" },
        { "tax id at the top level", """{"name":"Sample","type":"Business","taxId":"<ein>"}""" },
        { "ein under another name", """{"name":"Sample","type":"Business","business":{"einNumber":"<ein>"}}""" },
        { "sensitive inside metadata", """{"name":"Sample","type":"Trust","trust":{"sensitive":{"ein":{"op":"replace","value":"<ein>"}}}}""" },
        { "unknown name in sensitive", """{"name":"Sample","type":"Business","sensitive":{"eim":{"op":"replace","value":"<ein>"}}}""" },
        { "unknown name in a change", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace","value":"<ein>","vale":"<ein>"}}}""" },
        { "full-width mask", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace","value":"＊＊-＊＊＊6789"}}}""" },
        { "letter mask", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace","value":"XX-XXX6789"}}}""" },
        { "replace without a value", """{"name":"Sample","type":"Business","sensitive":{"ein":{"op":"replace"}}}""" },
        { "name of the stored member", """{"name":"Sample","type":"Business","business":{"legacyEin":"<ein>"}}""" },
        { "value without replace", """{"name":"Sample","type":"Business","sensitive":{"ein":{"value":"<ein>"}}}""" },
    };

    [Theory]
    [MemberData(nameof(RefusedBodies))]
    public async Task A_refused_request_never_repeats_what_was_sent(string name, string template)
    {
        var body = template.Replace("<ein>", EIN).Replace("<masked>", MASKED);
        var create = () => ReadAsync<CreateEntityRequest>(body, memoryPack: false, new CreateEntityRequestValidator());
        var update = () => ReadAsync<UpdateEntityRequest>(body, memoryPack: false, new UpdateEntityRequestValidator());
        var packed = () => ReadAsync<CreateEntityRequest>(body, memoryPack: true, new CreateEntityRequestValidator());

        var binaryCanCarry = !name.Contains("top level") && !name.Contains("another name")
                             && !name.Contains("inside metadata") && !name.Contains("unknown name")
                             && !name.Contains("stored member");
        foreach (var read in binaryCanCarry ? new Func<Task>[] { create, update, packed } : [create, update])
        {
            var error = (await read.Should().ThrowAsync<ValidationException>(name)).Which;
            var shown = error.Message + JsonSerializer.Serialize(error.Errors) + error;
            shown.Should().NotContain(DIGITS).And.NotContain(EIN).And.NotContain("6789");
        }
    }

    [Fact]
    public async Task A_retired_value_that_reaches_the_service_is_not_returned_or_stored()
    {
        var created = await service.CreateEntityAsync(Owner, new CreateEntityRequest
        {
            Name = "Sample",
            Type = EntityType.Business,
            Business = new BusinessEntityMetadata { RetiredEin = EIN },
        });

        created.Business!.RetiredEin.Should().BeNull();
        JsonSerializer.Serialize(created, Json).Should().NotContain(DIGITS).And.NotContain(EIN);
        db.Model.GetEntityTypes().SelectMany(type => type.GetProperties())
            .Should().NotContain(property => property.Name == nameof(BusinessEntityMetadata.RetiredEin));
    }

    [Fact]
    public void Formatting_the_metadata_does_not_show_an_EIN()
    {
        new BusinessEntityMetadata { RetiredEin = EIN, LegacyEin = EIN }.ToString().Should().NotContain(EIN);
        new TrustEntityMetadata { RetiredEin = EIN, LegacyEin = EIN }.ToString().Should().NotContain(EIN);
    }

    [Fact]
    public async Task An_EIN_in_the_stored_metadata_is_in_no_response()
    {
        var created = await CreateAsync(EntityType.Business, "98-7654321");
        var trust = await CreateAsync(EntityType.Trust, "98-7654321");
        (await db.Entities.SingleAsync(e => e.Id == created.Id)).Business!.LegacyEin = EIN;
        (await db.Entities.SingleAsync(e => e.Id == trust.Id)).Trust!.LegacyEin = EIN;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var list = await service.GetEntitiesAsync(Owner, Owner);
        foreach (var id in new[] { created.Id, trust.Id })
        {
            var detail = await service.GetEntityByIdAsync(Owner, id);
            var updated = await service.UpdateEntityAsync(Owner, id, new UpdateEntityRequest { Name = "Sample" }, db.EntityVersion(id));

            (detail.Business?.LegacyEin ?? detail.Trust?.LegacyEin).Should().BeNull();
            foreach (var text in Payloads(updated, detail, list.ToArray()))
                text.Should().NotContain(EIN).And.NotContain(DIGITS).And.NotContainEquivalentOf("legacyEin");
        }

        (await db.Entities.AsNoTracking().SingleAsync(e => e.Id == created.Id)).Business!.LegacyEin.Should().Be(EIN);
    }

    [Theory]
    [MemberData(nameof(MetadataWithAStoredEin))]
    public void No_serializer_writes_or_binds_an_EIN_of_the_stored_metadata(object metadata)
    {
        var type = metadata.GetType();
        var packed = MemoryPackSerializer.Serialize(type, metadata);

        JsonSerializer.Serialize(metadata, type, Json).Should().NotContain(EIN).And.NotContainEquivalentOf("legacyEin");
        System.Text.Encoding.UTF8.GetString(packed).Should().NotContain(EIN);
        System.Text.Encoding.Unicode.GetString(packed).Should().NotContain(EIN);
        LegacyEinOf(MemoryPackSerializer.Deserialize(type, packed)).Should().BeNull();
        LegacyEinOf(JsonSerializer.Deserialize($$"""{"legacyEin":"{{EIN}}","LegacyEin":"{{EIN}}"}""", type, Json)).Should().BeNull();
    }

    public static TheoryData<object> MetadataWithAStoredEin() =>
        new(new BusinessEntityMetadata { LegacyEin = EIN }, new TrustEntityMetadata { LegacyEin = EIN });

    private static string? LegacyEinOf(object? metadata) => metadata switch
    {
        BusinessEntityMetadata business => business.LegacyEin,
        TrustEntityMetadata trust => trust.LegacyEin,
        _ => throw new ArgumentException("Not entity metadata.", nameof(metadata))
    };

    [Theory]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"op":9}}}""", EntityErrorCodes.SensitiveOperationInvalid)]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"op":"replace"}}}""", EntityErrorCodes.SensitiveValueRequired)]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"value":"x"}}}""", EntityErrorCodes.SensitiveValueUnexpected)]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"op":"replace","value":"••••6789"}}}""", EntityErrorCodes.SensitiveValueMasked)]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"op":"replace","value":"1"}}}""", EntityErrorCodes.EinInvalid)]
    [InlineData("""{"name":"Sample","sensitive":{"eim":{}}}""", EntityErrorCodes.SensitiveMemberUnknown)]
    [InlineData("""{"name":"Sample","sensitive":{"ein":{"vale":"x"}}}""", EntityErrorCodes.SensitiveMemberUnknown)]
    [InlineData("""{"name":"Sample","ein":"x"}""", EntityErrorCodes.SensitiveValueMisplaced)]
    [InlineData("""{"name":"Sample","business":{"ein":"x"}}""", EntityErrorCodes.SensitiveValueMisplaced)]
    [InlineData("""{"name":"Sample","trust":{"ein":"x"}}""", EntityErrorCodes.SensitiveValueMisplaced)]
    public void A_refused_change_has_an_error_code_of_the_entity(string body, string code)
    {
        var request = JsonSerializer.Deserialize<UpdateEntityRequest>(body, Json)!;

        new UpdateEntityRequestValidator().Validate(request).Errors.Select(error => error.ErrorCode).Should().Equal(code);
    }

    [Fact]
    public void Creating_with_another_operation_has_an_error_code_of_the_entity()
    {
        var request = new CreateEntityRequest
        {
            Name = "Sample", Type = EntityType.Business,
            Sensitive = new EntitySensitiveChanges { Ein = new SensitiveFieldChange { Op = SensitiveFieldOperation.Clear } }
        };

        new CreateEntityRequestValidator().Validate(request).Errors.Select(error => error.ErrorCode)
            .Should().Equal(EntityErrorCodes.SensitiveOperationInvalid);
    }

    private Task<EntityDto> CreateAsync(EntityType type, string ein = EIN) =>
        service.CreateEntityAsync(Owner, new CreateEntityRequest
        {
            Name = "Sample " + Guid.NewGuid().ToString("N"),
            Type = type,
            Business = type == EntityType.Business ? new BusinessEntityMetadata() : null,
            Trust = type == EntityType.Trust
                ? new TrustEntityMetadata { Category = TrustCategory.Revocable }
                : null,
            Sensitive = new EntitySensitiveChanges
            {
                Ein = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = ein },
            },
        });

    private Task<EntityDto> ChangeAsync(Guid id, SensitiveFieldOperation op, string? value) =>
        service.UpdateEntityAsync(Owner, id, new UpdateEntityRequest
        {
            Name = "Sample",
            Sensitive = new EntitySensitiveChanges { Ein = new SensitiveFieldChange { Op = op, Value = value } },
        }, db.EntityVersion(id));

    private async Task<string?> StoredAsync(Guid id) =>
        (await db.Entities.AsNoTracking().SingleAsync(e => e.Id == id)).ProtectedValues;

    // Each response as it leaves in JSON and in MemoryPack.
    private static IEnumerable<string> Payloads(EntityDto created, EntityDetailDto detail, EntityDto[] list)
    {
        yield return JsonSerializer.Serialize(created, Json);
        yield return JsonSerializer.Serialize(detail, Json);
        yield return JsonSerializer.Serialize(list, Json);
        foreach (var bytes in new[]
                 {
                     MemoryPackSerializer.Serialize(created),
                     MemoryPackSerializer.Serialize(detail),
                     MemoryPackSerializer.Serialize(list),
                 })
        {
            yield return System.Text.Encoding.UTF8.GetString(bytes);
            yield return System.Text.Encoding.Unicode.GetString(bytes);
            yield return System.Text.Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1);
        }
    }

    // Reads a request the way a function does, from either wire format.
    private static async Task<T> ReadAsync<T>(string body, bool memoryPack, FluentValidation.IValidator<T> validator)
        where T : class
    {
        var context = new TestFunctionContext
        {
            InstanceServices = new ServiceCollection().AddSingleton(validator)
                .AddSingleton(ExceptionMiddlewareTestHost.CreateMemoryPackNegotiatingFactory())
                .BuildServiceProvider(),
        };
        if (memoryPack)
        {
            var request = JsonSerializer.Deserialize<T>(body, Json)!;
            context.Items[FunctionContextKeys.RequestBodyBytes] = MemoryPackSerializer.Serialize(request);
            context.Items[FunctionContextKeys.RequestContentType] = "application/x-memorypack";
        }
        else
        {
            context.Items[FunctionContextKeys.RequestBody] = body;
        }

        return await context.GetValidatedBodyAsync<T>();
    }
}
