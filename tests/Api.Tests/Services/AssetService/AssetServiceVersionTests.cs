using RajFinancial.Api.Services.Versioning;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;
using AssetServiceImpl = RajFinancial.Api.Services.AssetService.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Versions and in-place type changes on a relational database. <see cref="AssetServiceSqlServerTests"/>
///     repeats both on SQL Server.
/// </summary>
public sealed class AssetServiceVersionTests : IDisposable
{
    private const string OLD_VERSION = "00000000000000ff";
    private const string ACCOUNT_NUMBER = "TEST-0000-1234";

    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000021");
    private static readonly Guid ReaderId = Guid.Parse("bbbb0000-0000-0000-0000-000000000022");

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly Mock<IAuthorizationService> authorization = new();
    private readonly List<string> sql = [];

    public AssetServiceVersionTests()
    {
        connection.Open();
        authorization
            .Setup(a => a.CheckAccessAsync(OwnerId, OwnerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));
        authorization
            .Setup(a => a.CheckAccessAsync(ReaderId, OwnerId, DataCategories.Assets, AccessType.Read))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.DataAccessGrant, AccessType.Read));
        authorization
            .Setup(a => a.CheckAccessAsync(ReaderId, OwnerId, DataCategories.Assets, AccessType.Full))
            .ReturnsAsync(AccessDecision.Deny());

        using var db = NewContext();
        db.Database.EnsureCreated();
        db.Set<UserProfileEntity>().Add(new UserProfileEntity { Id = OwnerId, Email = "owner@example.test", DisplayName = "Test Owner" });
        db.SaveChanges();
    }

    public void Dispose() => connection.Dispose();

    [Fact]
    public async Task Every_response_carries_the_current_version_and_a_change_replaces_it()
    {
        var created = await CreateAsync();

        var updated = await RunAsync(s => s.UpdateAssetAsync(OwnerId, created.Id, Plain, created.Version));

        updated.Version.Should().NotBe(created.Version);
        (await RunAsync(s => s.GetAssetByIdAsync(OwnerId, created.Id)))!.Version.Should().Be(updated.Version);
        (await RunAsync(s => s.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery()))).Items.Single().Version.Should().Be(updated.Version);
    }

    [Fact]
    public async Task A_stale_version_changes_nothing()
    {
        var created = await CreateAsync();

        await ShouldBeStaleAsync(s => s.UpdateAssetAsync(OwnerId, created.Id, Plain with { Name = "Other" }, OLD_VERSION));
        await ShouldBeStaleAsync(s => s.DeleteAssetAsync(OwnerId, created.Id, OLD_VERSION));

        (await RunAsync(s => s.GetAssetByIdAsync(OwnerId, created.Id)))!.Should().BeEquivalentTo(
            new { created.Name, created.Version });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_saved_by_another_request_in_between_is_stale(bool switchType)
    {
        var created = await CreateAsync();
        var request = switchType ? Depreciable : Plain;

        await ShouldBeStaleAsync(
            s => s.UpdateAssetAsync(OwnerId, created.Id, request, created.Version), afterRead: RenameAsync);
        var current = await FindAsync(created.Id);
        await ShouldBeStaleAsync(
            s => s.DeleteAssetAsync(OwnerId, created.Id, Api.Services.Versioning.RecordVersion.Format(current.RowVersion)),
            afterRead: RenameAsync);

        var row = await FindAsync(created.Id);
        row.Should().BeOfType<Asset>();
        row.Name.Should().StartWith("Renamed elsewhere");
    }

    [Fact]
    public async Task Without_write_access_a_stale_version_looks_like_a_missing_asset()
    {
        var created = await CreateAsync();

        foreach (var version in new[] { created.Version, OLD_VERSION })
        {
            var update = () => RunAsync(s => s.UpdateAssetAsync(ReaderId, created.Id, Plain, version));
            var delete = () => RunAsync(s => s.DeleteAssetAsync(ReaderId, created.Id, version));

            (await update.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.NotFound);
            (await delete.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task A_type_change_updates_the_row_in_both_directions()
    {
        var created = await CreateAsync();
        await using (var db = NewContext())
        {
            var asset = await db.Assets.SingleAsync();
            asset.LegacyAccountNumber = "LEGACY";
            asset.IsDisposed = true;
            asset.DisposalNotes = "Sold";
            await db.SaveChangesAsync();
        }

        var original = await FindAsync(created.Id);
        sql.Clear();

        var depreciable = await UpdateCurrentAsync(created.Id, Depreciable);

        depreciable.IsDepreciable.Should().BeTrue();
        depreciable.Type.Should().Be(AssetType.Vehicle);
        depreciable.UpdatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(30));
        var asDepreciable = (await FindAsync(created.Id)).Should().BeOfType<DepreciableAsset>().Subject;
        asDepreciable.Should().BeEquivalentTo(
            new { DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = (int?)60, SalvageValue = (decimal?)10 });
        ShouldKeepTheRest(asDepreciable, original);

        var plain = await UpdateCurrentAsync(created.Id, Plain);

        plain.IsDepreciable.Should().BeFalse();
        var asPlain = await FindAsync(created.Id);
        asPlain.Should().BeOfType<Asset>();
        ShouldKeepTheRest(asPlain, original);
        (await CountAsync("\"UsefulLifeMonths\" IS NOT NULL OR \"SalvageValue\" IS NOT NULL OR \"InServiceDate\" IS NOT NULL"))
            .Should().Be(0, "the depreciation details are emptied");
        sql.Should().NotContain(text => text.Contains("DELETE") || text.Contains("INSERT"));
    }

    private static void ShouldKeepTheRest(Asset actual, Asset original)
    {
        actual.CreatedAt.Should().Be(original.CreatedAt);
        actual.UserId.Should().Be(original.UserId);
        actual.ProtectedValues.Should().Be(original.ProtectedValues).And.Contain(ACCOUNT_NUMBER);
        actual.ProtectedValueSuffixes.Should().Be(original.ProtectedValueSuffixes);
        actual.LegacyAccountNumber.Should().Be("LEGACY");
        actual.IsDisposed.Should().BeTrue();
        actual.DisposalNotes.Should().Be("Sold");
    }

    private static UpdateAssetRequest Plain => new() { Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1 };

    private static UpdateAssetRequest Depreciable => new()
    {
        Name = "Sample", Type = AssetType.Vehicle, CurrentValue = 1,
        DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = 60, SalvageValue = 10,
        InServiceDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    private Task<AssetDto> CreateAsync() => RunAsync(s => s.CreateAssetAsync(OwnerId, new CreateAssetRequest
    {
        Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1,
        Sensitive = new AssetSensitiveChanges
        {
            AccountNumber = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = ACCOUNT_NUMBER }
        }
    }));

    private async Task<AssetDto> UpdateCurrentAsync(Guid id, UpdateAssetRequest request)
    {
        var version = Api.Services.Versioning.RecordVersion.Format((await FindAsync(id)).RowVersion);
        return await RunAsync(s => s.UpdateAssetAsync(OwnerId, id, request, version));
    }

    private async Task ShouldBeStaleAsync(Func<AssetServiceImpl, Task> action, Func<Task>? afterRead = null)
    {
        var act = async () =>
        {
            await using var db = NewContext(afterRead);
            await action(NewService(db));
        };
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
    }

    private async Task RenameAsync()
    {
        await using var db = NewContext();
        (await db.Assets.SingleAsync()).Name = $"Renamed elsewhere {Guid.NewGuid()}";
        await db.SaveChangesAsync();
    }

    private async Task<T> RunAsync<T>(Func<AssetServiceImpl, Task<T>> action)
    {
        await using var db = NewContext();
        return await action(NewService(db));
    }

    private async Task RunAsync(Func<AssetServiceImpl, Task> action)
    {
        await using var db = NewContext();
        await action(NewService(db));
    }

    private AssetServiceImpl NewService(ApplicationDbContext db) => new(
        db,
        authorization.Object,
        new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()),
        NullLogger<AssetServiceImpl>.Instance);

    private async Task<Asset> FindAsync(Guid id)
    {
        await using var db = NewContext();
        return await db.Assets.AsNoTracking().SingleAsync(a => a.Id == id);
    }

    private async Task<long> CountAsync(string condition)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"Assets\" WHERE {condition}";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private ApplicationDbContext NewContext(Func<Task>? beforeSave = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .LogTo(sql.Add, [RelationalEventId.CommandExecuted]);
        if (beforeSave is not null)
            options.AddInterceptors(new BeforeSaveInterceptor(beforeSave));
        return new SqliteApplicationDbContext(options.Options);
    }
}
