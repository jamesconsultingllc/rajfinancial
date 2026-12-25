using RajFinancial.Api.Services.Versioning;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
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
///     Changes to an asset on SQL Server with the application's own database registration, whose
///     retrying strategy does not allow a transaction opened by the caller. All values are synthetic.
/// </summary>
public sealed class AssetServiceSqlServerTests(SqlServerTestDatabase database) : IClassFixture<SqlServerTestDatabase>
{
    private const string OLD_ACCOUNT_NUMBER = "TEST-0000-1234";
    private const string NEW_ACCOUNT_NUMBER = "TEST-0000-5678";
    private const string ROUTING_NUMBER = "123456780";

    private readonly Guid ownerId = Guid.NewGuid();

    [SqlServerFact]
    public async Task An_update_that_keeps_a_protected_value_cannot_restore_an_older_one()
    {
        var created = await CreateAsync();

        await ShouldLoseTheRaceAsync(created, (service, version) => service.UpdateAssetAsync(
            ownerId, created.Id,
            Plain(new AssetSensitiveChanges { AccountNumber = new SensitiveFieldChange(), RoutingNumber = Replace(ROUTING_NUMBER) }),
            version));

        (await FindAsync(created.Id)).ProtectedValues.Should().NotContain(ROUTING_NUMBER);
    }

    [SqlServerFact]
    public async Task A_delete_cannot_remove_a_change_it_has_not_seen()
    {
        var created = await CreateAsync();

        await ShouldLoseTheRaceAsync(created, (service, version) => service.DeleteAssetAsync(ownerId, created.Id, version));
    }

    [SqlServerFact]
    public async Task A_disposal_cannot_overwrite_a_change_it_has_not_seen()
    {
        var created = await CreateAsync();

        await ShouldLoseTheRaceAsync(created, (db, version) => NewDisposalService(db).DisposeAsync(ownerId, created.Id, Disposal, version));

        (await FindAsync(created.Id)).IsDisposed.Should().BeFalse();
    }

    [SqlServerFact]
    public async Task A_restore_cannot_overwrite_a_change_it_has_not_seen()
    {
        var created = await CreateAsync();
        var disposed = await DisposeAsync(created);

        await ShouldLoseTheRaceAsync(
            created with { Version = disposed.Version },
            (db, version) => NewDisposalService(db).RestoreAsync(ownerId, created.Id, version));

        (await FindAsync(created.Id)).Should().BeEquivalentTo(new { IsDisposed = true, Disposal.DisposalNotes });
    }

    [SqlServerFact]
    public async Task Another_change_cannot_undo_a_disposal_it_has_not_seen()
    {
        var created = await CreateAsync();

        var update = async () =>
        {
            await using var db = database.NewContext(beforeSave: () => DisposeAsync(created));
            await NewService(db).UpdateAssetAsync(ownerId, created.Id, Plain(), created.Version);
        };

        (await update.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
        (await FindAsync(created.Id)).IsDisposed.Should().BeTrue();
    }

    [SqlServerFact]
    public async Task A_type_change_cannot_overwrite_a_change_it_has_not_seen_in_either_direction()
    {
        var plain = await CreateAsync();
        await ShouldLoseTheRaceAsync(
            plain, (service, version) => service.UpdateAssetAsync(ownerId, plain.Id, Depreciable(), version));
        (await FindAsync(plain.Id)).Should().BeOfType<Asset>();

        var created = await CreateAsync();
        var depreciable = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Depreciable(), created.Version));
        await ShouldLoseTheRaceAsync(
            depreciable, (service, version) => service.UpdateAssetAsync(ownerId, depreciable.Id, Plain(), version));
        (await FindAsync(depreciable.Id)).Should().BeOfType<DepreciableAsset>();
    }

    [SqlServerFact]
    public async Task A_type_change_updates_the_same_row_in_both_directions()
    {
        await using (var db = database.NewContext())
        {
            db.Database.CreateExecutionStrategy().RetriesOnFailure.Should().BeTrue("the test must cover the retrying strategy");
        }

        var created = await CreateAsync();
        await using (var db = database.NewContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE [Assets] SET [AccountNumber] = 'LEGACY', [IsDisposed] = 1, [DisposalNotes] = 'Sold' WHERE [Id] = {created.Id}");
        }

        var original = await FindAsync(created.Id);

        var depreciable = await RunAsync(s => s.UpdateAssetAsync(
            ownerId, created.Id, Depreciable(), RecordVersion.Format(original.RowVersion)));
        depreciable.IsDepreciable.Should().BeTrue();
        var asDepreciable = (await FindAsync(created.Id)).Should().BeOfType<DepreciableAsset>().Subject;
        asDepreciable.Should().BeEquivalentTo(new
        {
            DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = (int?)60, SalvageValue = (decimal?)10
        });
        ShouldKeepTheRest(asDepreciable, original);

        var plain = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Plain(), depreciable.Version));
        plain.IsDepreciable.Should().BeFalse();
        plain.Version.Should().NotBe(depreciable.Version);
        var asPlain = await FindAsync(created.Id);
        asPlain.Should().BeOfType<Asset>();
        ShouldKeepTheRest(asPlain, original);

        await using var check = database.NewContext();
        var leftovers = await check.Database.SqlQuery<int>(
            $"""
             SELECT COUNT(*) AS [Value] FROM [Assets] WHERE [Id] = {created.Id}
             AND ([UsefulLifeMonths] IS NOT NULL OR [SalvageValue] IS NOT NULL OR [InServiceDate] IS NOT NULL)
             """).SingleAsync();
        leftovers.Should().Be(0);
    }

    private static void ShouldKeepTheRest(Asset actual, Asset original) =>
        actual.Should().BeEquivalentTo(new
        {
            original.CreatedAt, original.UserId, original.ProtectedValues, original.ProtectedValueSuffixes,
            LegacyAccountNumber = "LEGACY", IsDisposed = true, DisposalNotes = "Sold"
        });

    /// <summary>
    ///     Runs <paramref name="change"/> with the current version while a second context replaces the
    ///     account number between its read and its save.
    /// </summary>
    private Task ShouldLoseTheRaceAsync(AssetDto asset, Func<AssetServiceImpl, string, Task> change) =>
        ShouldLoseTheRaceAsync(asset, (db, version) => change(NewService(db), version));

    /// <inheritdoc cref="ShouldLoseTheRaceAsync(AssetDto, Func{AssetServiceImpl, string, Task})"/>
    private async Task ShouldLoseTheRaceAsync(AssetDto asset, Func<ApplicationDbContext, string, Task> change)
    {
        var act = async () =>
        {
            await using var db = database.NewContext(beforeSave: () => ReplaceAccountNumberAsync(asset));
            await change(db, asset.Version);
        };

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
        (await FindAsync(asset.Id)).ProtectedValues.Should().Contain(NEW_ACCOUNT_NUMBER).And.NotContain(OLD_ACCOUNT_NUMBER);
    }

    private async Task ReplaceAccountNumberAsync(AssetDto asset)
    {
        var changes = new AssetSensitiveChanges { AccountNumber = Replace(NEW_ACCOUNT_NUMBER) };
        var request = asset.IsDepreciable
            ? Depreciable() with { Type = AssetType.BankAccount, Sensitive = changes }
            : Plain(changes);
        await RunAsync(s => s.UpdateAssetAsync(ownerId, asset.Id, request, asset.Version));
    }

    private async Task<AssetDto> CreateAsync()
    {
        await using (var db = database.NewContext())
        {
            if (!await db.UserProfiles.AnyAsync(u => u.Id == ownerId))
            {
                db.UserProfiles.Add(new UserProfileEntity { Id = ownerId, Email = $"{ownerId:N}@example.test", DisplayName = "Test Owner" });
                await db.SaveChangesAsync();
            }
        }

        return await RunAsync(s => s.CreateAssetAsync(ownerId, new CreateAssetRequest
        {
            Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1,
            Sensitive = new AssetSensitiveChanges { AccountNumber = Replace(OLD_ACCOUNT_NUMBER) }
        }));
    }

    private async Task<Asset> FindAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Assets.AsNoTracking().SingleAsync(a => a.Id == id);
    }

    private async Task<T> RunAsync<T>(Func<AssetServiceImpl, Task<T>> action)
    {
        await using var db = database.NewContext();
        return await action(NewService(db));
    }

    private async Task<AssetDetailDto> DisposeAsync(AssetDto asset)
    {
        await using var db = database.NewContext();
        return await NewDisposalService(db).DisposeAsync(ownerId, asset.Id, Disposal, asset.Version);
    }

    private AssetServiceImpl NewService(ApplicationDbContext db) => new(
        db,
        NewAuthorization(),
        new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()),
        NullLogger<AssetServiceImpl>.Instance);

    private AssetDisposalService NewDisposalService(ApplicationDbContext db) =>
        new(db, NewAuthorization(), NullLogger<AssetDisposalService>.Instance);

    private IAuthorizationService NewAuthorization()
    {
        var authorization = new Mock<IAuthorizationService>();
        authorization
            .Setup(a => a.CheckAccessAsync(ownerId, ownerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));
        return authorization.Object;
    }

    private static DisposeAssetRequest Disposal => new()
    {
        DisposalDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), DisposalPrice = 100, DisposalNotes = "Sold"
    };

    private static UpdateAssetRequest Plain(AssetSensitiveChanges? sensitive = null) =>
        new() { Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1, Sensitive = sensitive };

    private static UpdateAssetRequest Depreciable() => new()
    {
        Name = "Sample", Type = AssetType.Vehicle, CurrentValue = 1,
        DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = 60, SalvageValue = 10,
        InServiceDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    private static SensitiveFieldChange Replace(string value) => new() { Op = SensitiveFieldOperation.Replace, Value = value };
}
