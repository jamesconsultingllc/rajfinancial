using RajFinancial.Api.Services.Versioning;
using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Tests.Contracts;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;
using AssetServiceImpl = RajFinancial.Api.Services.AssetService.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Metadata and protected values through the asset service on a relational database. Every step
///     uses a fresh context, so results come from stored columns. All identifiers are synthetic.
/// </summary>
public sealed class AssetServiceTypeDetailTests : IDisposable
{
    private const string ACCOUNT_NUMBER = "TEST-0000-1234";
    private const string ROUTING_NUMBER = "123456780";
    private const string EIN = "00-0001234";
    private const string VIN = "TESTV1N0000123456";
    private const string SELECT_KEYWORD = "SELECT";

    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000011");

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly List<string> sql = [];
    private readonly List<string> logs = [];
    private readonly Mock<ILogger<AssetServiceImpl>> logger = new();
    private readonly Mock<IAuthorizationService> authorization = new();

    public AssetServiceTypeDetailTests()
    {
        connection.Open();
        logger.Setup(l => l.IsEnabled(LogLevel.Warning)).Returns(true);
        logger.Setup(l => l.Log(
                LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => logs.Add($"{call.Arguments[2]}{call.Arguments[3]}")));
        authorization
            .Setup(a => a.CheckAccessAsync(It.IsAny<Guid>(), OwnerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));

        using var db = NewContext();
        db.Database.EnsureCreated();
        db.Set<UserProfileEntity>().Add(new UserProfileEntity { Id = OwnerId, Email = "owner@example.test", DisplayName = "Test Owner" });
        db.SaveChanges();
    }

    public static TheoryData<AssetType> Types => AssetTypeSamples.Types;

    public void Dispose() => connection.Dispose();

    [Theory]
    [MemberData(nameof(Types))]
    public async Task Metadata_is_stored_and_returned_by_create_list_and_detail(AssetType type)
    {
        var metadata = AssetTypeSamples.All[type];

        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(type) with { Metadata = metadata }));

        var listed = (await RunAsync(s => s.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery()))).Items.Should().ContainSingle().Subject;
        var detail = await RunAsync(s => s.GetAssetByIdAsync(OwnerId, created.Id));
        foreach (var returned in new[] { created.Metadata, listed.Metadata, detail!.Metadata })
        {
            returned.Should().BeOfType(metadata.GetType());
            returned.Should().BeEquivalentTo(metadata, options => options.PreferringRuntimeMemberTypes());
        }
    }

    [Fact]
    public async Task Update_replaces_metadata_and_leaving_it_out_keeps_it()
    {
        var created = await RunAsync(s => s.CreateAssetAsync(
            OwnerId, NewRequest(AssetType.Vehicle) with { Metadata = AssetTypeSamples.All[AssetType.Vehicle] }));

        var changed = await UpdateAsync(created.Id, AssetType.BankAccount, metadataOf: AssetType.BankAccount);
        changed.Metadata.Should().Be(AssetTypeSamples.All[AssetType.BankAccount]);

        (await UpdateAsync(created.Id, AssetType.BankAccount)).Metadata.Should().Be(changed.Metadata);
        (await FindAsync(created.Id)).MetadataJson.Should().NotBeNull();
    }

    [Fact]
    public async Task Changing_the_type_without_metadata_removes_the_details_of_the_earlier_type()
    {
        var created = await RunAsync(s => s.CreateAssetAsync(
            OwnerId, NewRequest(AssetType.Vehicle) with { Metadata = AssetTypeSamples.All[AssetType.Vehicle] }));

        (await UpdateAsync(created.Id, AssetType.Other)).Metadata.Should().BeNull();
        (await FindAsync(created.Id)).MetadataJson.Should().BeNull();
    }

    [Theory]
    [InlineData("""{"type":"BankAccount","bankAccountType":"Cd","maturityDate":"+10000-01-01T00:00:00Z"}""")]
    [InlineData("""{"type":"Spaceship"}""")]
    [InlineData("not JSON")]
    public async Task Unreadable_stored_metadata_is_left_out_and_logged_by_id(string stored)
    {
        await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.Vehicle) with { Metadata = AssetTypeSamples.All[AssetType.Vehicle] }));
        var broken = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.BankAccount)));
        await using (var db = NewContext())
        {
            (await db.Assets.SingleAsync(a => a.Id == broken.Id)).MetadataJson = stored;
            await db.SaveChangesAsync();
        }

        var listed = (await RunAsync(s => s.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery()))).Items;
        var detail = await RunAsync(s => s.GetAssetByIdAsync(OwnerId, broken.Id));
        await UpdateAsync(broken.Id, AssetType.BankAccount);

        listed.Should().HaveCount(2).And.ContainSingle(a => a.Metadata == null).Which.Id.Should().Be(broken.Id);
        detail!.Metadata.Should().BeNull();
        logs.Should().HaveCount(3).And.OnlyContain(text => text.Contains(broken.Id.ToString()) && !text.Contains(stored));
        (await FindAsync(broken.Id)).MetadataJson.Should().Be(stored, "an update without metadata leaves it alone");
    }

    [Fact]
    public async Task Depreciable_switch_keeps_unreadable_stored_metadata_in_both_directions()
    {
        const string stored = """{"type":"Spaceship"}""";
        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.Vehicle)));
        await using (var db = NewContext())
        {
            (await db.Assets.SingleAsync(a => a.Id == created.Id)).MetadataJson = stored;
            await db.SaveChangesAsync();
        }

        foreach (var method in new[] { DepreciationMethod.StraightLine, DepreciationMethod.None })
        {
            var version = RecordVersion.Format((await FindAsync(created.Id)).RowVersion);
            await RunAsync(s => s.UpdateAssetAsync(OwnerId, created.Id, new UpdateAssetRequest
            {
                Name = "Sample", Type = AssetType.Vehicle, CurrentValue = 1, DepreciationMethod = method
            }, version));

            var row = await FindAsync(created.Id);
            (row is DepreciableAsset).Should().Be(method != DepreciationMethod.None);
            row.MetadataJson.Should().Be(stored);
        }
    }

    [Fact]
    public async Task Depreciable_switch_keeps_protected_values_and_metadata()
    {
        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.Vehicle) with
        {
            Metadata = AssetTypeSamples.All[AssetType.Vehicle],
            Sensitive = new AssetSensitiveChanges { AccountNumber = Replace(ACCOUNT_NUMBER), Vin = Replace(VIN) }
        }));

        var updated = await RunAsync(s => s.UpdateAssetAsync(OwnerId, created.Id, new UpdateAssetRequest
        {
            Name = "Sample", Type = AssetType.Vehicle, CurrentValue = 1,
            DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = 60,
            Sensitive = new AssetSensitiveChanges { AccountNumber = Clear() }
        }, created.Version));

        updated.IsDepreciable.Should().BeTrue();
        updated.Metadata.Should().Be(AssetTypeSamples.All[AssetType.Vehicle]);
        updated.Sensitive.Vin.Masked.Should().Be("•••••••••••123456");
        updated.Sensitive.AccountNumber.HasValue.Should().BeFalse();
        (await FindAsync(created.Id)).ProtectedValues.Should().Be($$"""{"vin":"{{VIN}}"}""");
    }

    [Theory]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), ACCOUNT_NUMBER, "••••1234")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "1234", "••••")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), " TQ7 ", "••••")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "TQZX123", "••••")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "TQZX1234", "••••1234")]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), ROUTING_NUMBER, "••••6780")]
    [InlineData(AssetType.Business, nameof(AssetSensitiveChanges.Ein), EIN, "••••1234")]
    [InlineData(AssetType.Business, nameof(AssetSensitiveChanges.Ein), "000001234", "••••1234")]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), VIN, "•••••••••••123456")]
    public async Task Protected_value_is_returned_masked_and_never_in_full(
        AssetType type, string field, string value, string masked)
    {
        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(type) with { Sensitive = Change(field, Replace(value)) }));
        var listed = (await RunAsync(s => s.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery()))).Items.Single();
        var detail = (await RunAsync(s => s.GetAssetByIdAsync(OwnerId, created.Id)))!;

        foreach (var sensitive in new[] { created.Sensitive, listed.Sensitive, detail.Sensitive })
            ValueOf(sensitive, field).Should().Be(new SensitiveValueDto { HasValue = true, Masked = masked });

        var bodies = new[]
        {
            JsonSerializer.Serialize(created), JsonSerializer.Serialize(listed), JsonSerializer.Serialize(detail),
            System.Text.Encoding.UTF8.GetString(MemoryPackSerializer.Serialize(listed)),
            System.Text.Encoding.UTF8.GetString(MemoryPackSerializer.Serialize(detail))
        };
        bodies.Should().OnlyContain(body => !body.Contains(value.Trim()));
    }

    [Fact]
    public async Task Update_keeps_replaces_and_clears_each_value_separately()
    {
        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.BankAccount) with
        {
            Sensitive = new AssetSensitiveChanges { AccountNumber = Replace(ACCOUNT_NUMBER), RoutingNumber = Replace(ROUTING_NUMBER) }
        }));
        var stored = (await FindAsync(created.Id)).ProtectedValues;

        (await UpdateAsync(created.Id, AssetType.BankAccount)).Sensitive.Should().Be(created.Sensitive);
        (await FindAsync(created.Id)).ProtectedValues.Should().Be(stored);

        await UpdateAsync(created.Id, AssetType.BankAccount, new AssetSensitiveChanges { AccountNumber = new SensitiveFieldChange() });
        (await FindAsync(created.Id)).ProtectedValues.Should().Be(stored);

        var replaced = await UpdateAsync(
            created.Id, AssetType.BankAccount, new AssetSensitiveChanges { AccountNumber = Replace("TEST-0000-5678") });
        replaced.Sensitive.AccountNumber.Masked.Should().Be("••••5678");
        replaced.Sensitive.RoutingNumber.Masked.Should().Be("••••6780");

        var cleared = await UpdateAsync(
            created.Id, AssetType.BankAccount, new AssetSensitiveChanges { AccountNumber = Clear(), RoutingNumber = Clear() });
        cleared.Sensitive.Should().Be(new AssetSensitiveDto());
        var row = await FindAsync(created.Id);
        row.ProtectedValues.Should().BeNull();
        row.ProtectedValueSuffixes.Should().BeNull();
    }

    [Theory]
    [InlineData(SensitiveFieldOperation.Clear)]
    [InlineData(SensitiveFieldOperation.Replace)]
    public async Task Replacing_or_clearing_the_account_number_empties_the_earlier_column(SensitiveFieldOperation operation)
    {
        // A replacement sends the stored number again, which also has to empty the column.
        var change = operation == SensitiveFieldOperation.Clear ? Clear() : Replace(ACCOUNT_NUMBER);
        var created = await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.BankAccount)));
        await using (var db = NewContext())
        {
            (await db.Assets.SingleAsync()).LegacyAccountNumber = ACCOUNT_NUMBER;
            await db.SaveChangesAsync();
        }

        await UpdateAsync(created.Id, AssetType.BankAccount);
        (await FindAsync(created.Id)).LegacyAccountNumber.Should().Be(ACCOUNT_NUMBER);

        await UpdateAsync(created.Id, AssetType.BankAccount, new AssetSensitiveChanges { AccountNumber = change });
        (await FindAsync(created.Id)).LegacyAccountNumber.Should().BeNull();
    }

    [Fact]
    public async Task List_query_does_not_read_the_protected_values()
    {
        await RunAsync(s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.BankAccount)));
        sql.Clear();

        await RunAsync(s => s.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery()));

        var query = sql.Should().ContainSingle(text => text.Contains(SELECT_KEYWORD)).Subject;
        query.Should().Contain($"\"{nameof(Asset.ProtectedValueSuffixes)}\"");
        query.Should().NotContain($"\"{nameof(Asset.ProtectedValues)}\"").And.NotContain("\"AccountNumber\"");
    }

    [Fact]
    public async Task Stored_values_go_through_the_protector()
    {
        var protector = new Mock<ISensitiveValueProtector>();
        protector.Setup(p => p.Protect(It.IsAny<string>())).Returns("protected-form");

        var created = await RunAsync(
            s => s.CreateAssetAsync(OwnerId, NewRequest(AssetType.Vehicle) with { Sensitive = new() { Vin = Replace(VIN) } }),
            protector.Object);

        var row = await FindAsync(created.Id);
        row.ProtectedValues.Should().Be("protected-form");
        row.ProtectedValueSuffixes.Should().Be("""{"vin":"123456"}""");
    }

    private async Task<AssetDto> UpdateAsync(
        Guid id, AssetType type, AssetSensitiveChanges? sensitive = null, AssetType? metadataOf = null) =>
        await RunAsync(async s => await s.UpdateAssetAsync(OwnerId, id, new UpdateAssetRequest
        {
            Name = "Sample", Type = type, CurrentValue = 1, Sensitive = sensitive,
            Metadata = metadataOf is { } key ? AssetTypeSamples.All[key] : null
        }, RecordVersion.Format((await FindAsync(id)).RowVersion)));

    private async Task<T> RunAsync<T>(Func<AssetServiceImpl, Task<T>> action, ISensitiveValueProtector? protector = null)
    {
        await using var db = NewContext();
        return await action(new AssetServiceImpl(
            db,
            authorization.Object,
            new AssetSensitiveValues(protector ?? new UnencryptedSensitiveValueProtector()),
            logger.Object));
    }

    private async Task<Asset> FindAsync(Guid id)
    {
        await using var db = NewContext();
        return await db.Assets.AsNoTracking().SingleAsync(a => a.Id == id);
    }

    private ApplicationDbContext NewContext() => new SqliteApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlite(connection)
        .LogTo(sql.Add, [Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted])
        .Options);

    private static CreateAssetRequest NewRequest(AssetType type) => new() { Name = "Sample", Type = type, CurrentValue = 1 };

    private static SensitiveFieldChange Replace(string value) => new() { Op = SensitiveFieldOperation.Replace, Value = value };

    private static SensitiveFieldChange Clear() => new() { Op = SensitiveFieldOperation.Clear };

    private static AssetSensitiveChanges Change(string field, SensitiveFieldChange change) => field switch
    {
        nameof(AssetSensitiveChanges.AccountNumber) => new() { AccountNumber = change },
        nameof(AssetSensitiveChanges.RoutingNumber) => new() { RoutingNumber = change },
        nameof(AssetSensitiveChanges.Ein) => new() { Ein = change },
        _ => new() { Vin = change }
    };

    private static SensitiveValueDto ValueOf(AssetSensitiveDto values, string field) => field switch
    {
        nameof(AssetSensitiveChanges.AccountNumber) => values.AccountNumber,
        nameof(AssetSensitiveChanges.RoutingNumber) => values.RoutingNumber,
        nameof(AssetSensitiveChanges.Ein) => values.Ein,
        _ => values.Vin
    };
}
