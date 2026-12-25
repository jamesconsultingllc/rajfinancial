using RajFinancial.Api.Services.Versioning;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Data.Interceptors;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Unit tests for <see cref="Api.Services.AssetService.AssetService"/>.
///     Uses InMemoryDatabase for EF Core and mocked IAuthorizationService.
/// </summary>
public sealed class AssetServiceTests : IDisposable
{
    private const string ANY_VERSION = "0000000000000001";

    private readonly ApplicationDbContext dbContext;
    private readonly Mock<IAuthorizationService> authMock;
    private readonly Api.Services.AssetService.AssetService service;

    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid AdvisorId = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid StrangerId = Guid.Parse("dddd0000-0000-0000-0000-000000000004");

    public AssetServiceTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new InMemoryRowVersionInterceptor())
            .Options;

        dbContext = new ApplicationDbContext(options);
        authMock = new Mock<IAuthorizationService>();
        var logger = new Mock<ILogger<Api.Services.AssetService.AssetService>>();

        // Default: owner always granted
        authMock.Setup(a => a.CheckAccessAsync(OwnerId, OwnerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));

        // Advisor granted read, denied write
        authMock.Setup(a => a.CheckAccessAsync(AdvisorId, OwnerId, DataCategories.Assets, AccessType.Read))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.DataAccessGrant, AccessType.Read));
        authMock.Setup(a => a.CheckAccessAsync(AdvisorId, OwnerId, DataCategories.Assets, AccessType.Full))
            .ReturnsAsync(AccessDecision.Deny());

        // Stranger denied everything
        authMock.Setup(a => a.CheckAccessAsync(StrangerId, OwnerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Deny());

        service = new Api.Services.AssetService.AssetService(
            dbContext, authMock.Object, new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()), logger.Object);
    }

    public void Dispose()
    {
        dbContext.Dispose();
    }

    // =========================================================================
    // CreateAssetAsync
    // =========================================================================

    [Fact]
    public async Task CreateAsset_BasicAsset_ReturnsDto()
    {
        var request = new CreateAssetRequest
        {
            Name = "Chase Checking",
            Type = AssetType.BankAccount,
            CurrentValue = 5000
        };

        var result = await service.CreateAssetAsync(OwnerId, request);

        result.Should().NotBeNull();
        result.Id.Should().NotBeEmpty();
        result.Name.Should().Be("Chase Checking");
        result.Type.Should().Be(AssetType.BankAccount);
        result.CurrentValue.Should().Be(5000);
        result.IsDepreciable.Should().BeFalse();
        result.IsDisposed.Should().BeFalse();
        result.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CreateAsset_DepreciableAsset_SetsIsDepreciable()
    {
        var request = new CreateAssetRequest
        {
            Name = "Honda Civic",
            Type = AssetType.Vehicle,
            CurrentValue = 25000,
            PurchasePrice = 30000,
            DepreciationMethod = DepreciationMethod.StraightLine,
            UsefulLifeMonths = 60,
            SalvageValue = 5000
        };

        var result = await service.CreateAssetAsync(OwnerId, request);

        result.IsDepreciable.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsset_DepreciationMethodNone_CreatesBaseAsset()
    {
        var request = new CreateAssetRequest
        {
            Name = "Savings",
            Type = AssetType.BankAccount,
            CurrentValue = 10000,
            DepreciationMethod = DepreciationMethod.None
        };

        var result = await service.CreateAssetAsync(OwnerId, request);

        result.IsDepreciable.Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsset_PersistsToDatabase()
    {
        var request = new CreateAssetRequest
        {
            Name = "Test Asset",
            Type = AssetType.Investment,
            CurrentValue = 1000
        };

        var result = await service.CreateAssetAsync(OwnerId, request);

        var inDb = await dbContext.Assets.FindAsync(result.Id);
        inDb.Should().NotBeNull();
        inDb.Name.Should().Be("Test Asset");
        inDb.UserId.Should().Be(OwnerId);
    }

    // =========================================================================
    // GetAssetsAsync
    // =========================================================================

    [Fact]
    public async Task GetAssets_ReturnsOnlyOwnerAssets()
    {
        var otherId = Guid.NewGuid();
        await SeedAssetAsync(OwnerId, "Owner Asset");
        await SeedAssetAsync(otherId, "Other Asset");

        var results = (await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery())).Items;

        results.Should().HaveCount(1);
        results[0].Name.Should().Be("Owner Asset");
    }

    [Fact]
    public async Task GetAssets_ExcludesDisposedByDefault()
    {
        await SeedAssetAsync(OwnerId, "Active");
        await SeedAssetAsync(OwnerId, "Disposed", isDisposed: true);

        var results = (await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery())).Items;

        results.Should().HaveCount(1);
        results[0].Name.Should().Be("Active");
    }

    [Fact]
    public async Task GetAssets_IncludesDisposedWhenRequested()
    {
        await SeedAssetAsync(OwnerId, "Active");
        await SeedAssetAsync(OwnerId, "Disposed", isDisposed: true);

        var results = (await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery { Disposed = AssetDisposedFilter.All })).Items;

        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAssets_FiltersByType()
    {
        await SeedAssetAsync(OwnerId, "Checking", assetType: AssetType.BankAccount);
        await SeedAssetAsync(OwnerId, "Car", assetType: AssetType.Vehicle);

        var results = (await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle) })).Items;

        results.Should().HaveCount(1);
        results[0].Name.Should().Be("Car");
    }

    [Fact]
    public async Task GetAssets_FiltersBySeveralTypes()
    {
        await SeedAssetAsync(OwnerId, "Checking", assetType: AssetType.BankAccount);
        await SeedAssetAsync(OwnerId, "Car", assetType: AssetType.Vehicle);
        await SeedAssetAsync(OwnerId, "Coin", assetType: AssetType.Collectible);

        var page = await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery
        {
            Types = AssetTypeFilter.Of(AssetType.Vehicle, AssetType.BankAccount)
        });

        page.Items.Select(a => a.Name).Should().Equal("Car", "Checking");
    }

    [Fact]
    public async Task GetAssets_UnauthorizedUser_ThrowsNotFound()
    {
        await SeedAssetAsync(OwnerId, "Asset");

        var act = () => service.GetAssetsAsync(StrangerId, OwnerId, new AssetListQuery());

        // IDOR prevention (ADR 0001): list-scope deny is shaped as a missing
        // owner, not a 403. See OWASP A01 — id enumeration.
        await act.Should().ThrowAsync<NotFoundException>();
    }

    // =========================================================================
    // GetAssetByIdAsync
    // =========================================================================

    [Fact]
    public async Task GetAssetById_ExistingAsset_ReturnsDetailDto()
    {
        var asset = await SeedAssetAsync(OwnerId, "My Asset");

        var result = await service.GetAssetByIdAsync(OwnerId, asset.Id);

        result.Should().NotBeNull();
        result.Name.Should().Be("My Asset");
        result.IsDepreciable.Should().BeFalse();
    }

    [Fact]
    public async Task GetAssetById_DepreciableAsset_IncludesComputedFields()
    {
        var asset = await SeedDepreciableAssetAsync(OwnerId, "Car", 30000, 5000, 60,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var result = await service.GetAssetByIdAsync(OwnerId, asset.Id);

        result.Should().NotBeNull();
        result.IsDepreciable.Should().BeTrue();
        result.DepreciationMethod.Should().Be(DepreciationMethod.StraightLine);
        result.AccumulatedDepreciation.Should().NotBeNull();
        result.BookValue.Should().NotBeNull();
        result.MonthlyDepreciation.Should().NotBeNull();
    }

    [Fact]
    public async Task GetDepreciationSchedule_agrees_with_the_asset_detail()
    {
        var asset = await SeedDepreciableAssetAsync(OwnerId, "Car", 30000, 5000, 60,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var schedule = await service.GetDepreciationScheduleAsync(OwnerId, asset.Id);
        var detail = await service.GetAssetByIdAsync(OwnerId, asset.Id);

        schedule!.BookValue.Should().Be(detail!.BookValue);
        schedule.AccumulatedDepreciation.Should().Be(detail.AccumulatedDepreciation);
        schedule.Years.Should().HaveCount(5);
        schedule.Years[^1].ClosingBookValue.Should().Be(5000);
    }

    [Fact]
    public async Task GetDepreciationSchedule_of_an_asset_that_does_not_depreciate_is_refused()
    {
        var asset = await SeedAssetAsync(OwnerId, "Painting");

        var act = () => service.GetDepreciationScheduleAsync(OwnerId, asset.Id);

        (await act.Should().ThrowAsync<BusinessRuleException>())
            .Which.ErrorCode.Should().Be(AssetErrorCodes.NotDepreciable);
    }

    [Fact]
    public async Task GetDepreciationSchedule_of_a_missing_asset_is_null()
    {
        var result = await service.GetDepreciationScheduleAsync(OwnerId, Guid.NewGuid());

        result.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetDepreciationSchedule_without_access_is_the_same_not_found(bool depreciable)
    {
        var asset = depreciable
            ? await SeedDepreciableAssetAsync(OwnerId, "Car", 30000, 5000, 60,
                new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            : await SeedAssetAsync(OwnerId, "Painting");

        var act = () => service.GetDepreciationScheduleAsync(StrangerId, asset.Id);

        var denied = (await act.Should().ThrowAsync<NotFoundException>()).Which;
        denied.Message.Should().Be(NotFoundException.Asset(asset.Id).Message);
        denied.ErrorCode.Should().Be(NotFoundException.Asset(asset.Id).ErrorCode);
    }

    [Fact]
    public async Task GetAssetById_NotFound_ReturnsNull()
    {
        var result = await service.GetAssetByIdAsync(OwnerId, Guid.NewGuid());
        result.Should().BeNull();
    }

    [Fact]
    public async Task GetAssetById_UnauthorizedUser_ThrowsNotFound_WithSamePayloadAsMissing()
    {
        var asset = await SeedAssetAsync(OwnerId, "Asset");
        var missingAssetId = Guid.NewGuid();

        // IDOR prevention (ADR 0001 / OWASP A01): cross-user GET-by-id must be
        // byte-identical to a GET-by-id for an asset that does not exist, so
        // an attacker cannot enumerate ids by status code or body shape.
        // The service layer returns null for "missing"; the function layer
        // converts that null to NotFoundException.Asset(id). For "denied",
        // the service throws NotFoundException.Asset(id) directly. Both end
        // states must produce the same exception payload.
        var deniedAct = () => service.GetAssetByIdAsync(StrangerId, asset.Id);
        var denied = (await deniedAct.Should().ThrowAsync<NotFoundException>()).Which;

        var expected = NotFoundException.Asset(asset.Id);
        denied.ErrorCode.Should().Be(expected.ErrorCode);
        denied.Message.Should().Be(expected.Message);

        // Sanity: the missing-id path on the service returns null (not throws).
        var missing = await service.GetAssetByIdAsync(OwnerId, missingAssetId);
        missing.Should().BeNull();
    }

    // =========================================================================
    // UpdateAssetAsync
    // =========================================================================

    [Fact]
    public async Task UpdateAsset_UpdatesFields()
    {
        var asset = await SeedAssetAsync(OwnerId, "Old Name");
        var request = new UpdateAssetRequest
        {
            Name = "New Name",
            Type = AssetType.Investment,
            CurrentValue = 99999
        };

        var result = await service.UpdateAssetAsync(OwnerId, asset.Id, request, RecordVersion.Format(asset.RowVersion));

        result.Name.Should().Be("New Name");
        result.Type.Should().Be(AssetType.Investment);
        result.CurrentValue.Should().Be(99999);
        result.UpdatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task UpdateAsset_NotFound_ThrowsNotFound()
    {
        var request = new UpdateAssetRequest { Name = "X", Type = AssetType.BankAccount, CurrentValue = 1 };

        var act = () => service.UpdateAssetAsync(OwnerId, Guid.NewGuid(), request, ANY_VERSION);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task UpdateAsset_UnauthorizedUser_ThrowsNotFound_WithSamePayloadAsMissing()
    {
        var asset = await SeedAssetAsync(OwnerId, "Asset");
        var request = new UpdateAssetRequest { Name = "X", Type = AssetType.BankAccount, CurrentValue = 1 };

        var act = () => service.UpdateAssetAsync(AdvisorId, asset.Id, request, RecordVersion.Format(asset.RowVersion));

        // IDOR prevention (ADR 0001): cross-user write deny must surface as a
        // NotFoundException with the same shape as Update against a missing id.
        var denied = (await act.Should().ThrowAsync<NotFoundException>()).Which;
        var expected = NotFoundException.Asset(asset.Id);
        denied.ErrorCode.Should().Be(expected.ErrorCode);
        denied.Message.Should().Be(expected.Message);
    }

    [Fact]
    public async Task The_in_memory_database_gives_versions_that_a_change_accepts()
    {
        var created = await service.CreateAssetAsync(
            OwnerId, new CreateAssetRequest { Name = "Sample", Type = AssetType.Other, CurrentValue = 1 });
        RecordVersion.TryParseEntityTag(RecordVersion.ToEntityTag(created.Version), out _).Should().BeTrue($"'{created.Version}' is a version");

        var updated = await service.UpdateAssetAsync(
            OwnerId, created.Id, new UpdateAssetRequest { Name = "Other", Type = AssetType.Other, CurrentValue = 1 }, created.Version);
        updated.Version.Should().NotBe(created.Version);
    }

    [Fact]
    public async Task UpdateAsset_DepreciableToBase_SwitchesType()
    {
        var asset = await SeedDepreciableAssetAsync(OwnerId, "Car", 30000, 5000, 60,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var request = new UpdateAssetRequest
        {
            Name = "Now A Bank Account",
            Type = AssetType.BankAccount,
            CurrentValue = 5000
        };

        var result = await service.UpdateAssetAsync(OwnerId, asset.Id, request, RecordVersion.Format(asset.RowVersion));

        result.IsDepreciable.Should().BeFalse();
        result.Name.Should().Be("Now A Bank Account");

        // Verify in DB it's now a base Asset, not DepreciableAsset
        var inDb = await dbContext.Assets.FindAsync(asset.Id);
        inDb.Should().BeOfType<Asset>();
    }

    // =========================================================================
    // DeleteAssetAsync
    // =========================================================================

    [Fact]
    public async Task DeleteAsset_RemovesFromDatabase()
    {
        var asset = await SeedAssetAsync(OwnerId, "To Delete");

        await service.DeleteAssetAsync(OwnerId, asset.Id, RecordVersion.Format(asset.RowVersion));

        var inDb = await dbContext.Assets.FindAsync(asset.Id);
        inDb.Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsset_NotFound_ThrowsNotFound()
    {
        var act = () => service.DeleteAssetAsync(OwnerId, Guid.NewGuid(), ANY_VERSION);
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task DeleteAsset_UnauthorizedUser_ThrowsNotFound_WithSamePayloadAsMissing()
    {
        var asset = await SeedAssetAsync(OwnerId, "Asset");

        var act = () => service.DeleteAssetAsync(AdvisorId, asset.Id, RecordVersion.Format(asset.RowVersion));

        // IDOR prevention (ADR 0001): cross-user delete deny must surface as a
        // NotFoundException with the same shape as Delete against a missing id.
        var denied = (await act.Should().ThrowAsync<NotFoundException>()).Which;
        var expected = NotFoundException.Asset(asset.Id);
        denied.ErrorCode.Should().Be(expected.ErrorCode);
        denied.Message.Should().Be(expected.Message);
    }

    // =========================================================================
    // Advisor (read-only) access
    // =========================================================================

    [Fact]
    public async Task GetAssets_AdvisorWithReadAccess_Succeeds()
    {
        await SeedAssetAsync(OwnerId, "Owner Asset");

        var results = (await service.GetAssetsAsync(AdvisorId, OwnerId, new AssetListQuery())).Items;

        results.Should().HaveCount(1);
        results[0].Name.Should().Be("Owner Asset");
    }

    [Fact]
    public async Task GetAssetById_AdvisorWithReadAccess_Succeeds()
    {
        var asset = await SeedAssetAsync(OwnerId, "Owner Asset");

        var result = await service.GetAssetByIdAsync(AdvisorId, asset.Id);

        result.Should().NotBeNull();
        result.Name.Should().Be("Owner Asset");
    }

    // =========================================================================
    // Ordering
    // =========================================================================

    [Fact]
    public async Task GetAssets_ReturnsOrderedByName()
    {
        await SeedAssetAsync(OwnerId, "Zebra Fund");
        await SeedAssetAsync(OwnerId, "Alpha Account");
        await SeedAssetAsync(OwnerId, "Middle Investment");

        var results = (await service.GetAssetsAsync(OwnerId, OwnerId, new AssetListQuery())).Items;

        results.Should().HaveCount(3);
        results[0].Name.Should().Be("Alpha Account");
        results[1].Name.Should().Be("Middle Investment");
        results[2].Name.Should().Be("Zebra Fund");
    }

    // =========================================================================
    // GetSummaryAsync
    // =========================================================================

    [Fact]
    public async Task GetSummary_GranteeWithReadAccess_GetsTheTotalsOfTheOwner()
    {
        await SeedAssetAsync(OwnerId, "Checking");
        await SeedAssetAsync(OwnerId, "Car", AssetType.Vehicle, isDisposed: true);
        await SeedAssetAsync(AdvisorId, "Own asset of the grantee");

        var summary = await service.GetSummaryAsync(AdvisorId, OwnerId);

        summary.TotalValue.Should().Be(1000);
        summary.TotalAssets.Should().Be(1);
        summary.DisposedAssets.Should().Be(1);
        summary.ByType.Should().ContainSingle().Which.Type.Should().Be(AssetType.BankAccount);
    }

    [Fact]
    public async Task GetSummary_WithoutAssets_IsEmpty()
    {
        var summary = await service.GetSummaryAsync(OwnerId, OwnerId);

        summary.Should().BeEquivalentTo(
            new PortfolioSummaryDto { TotalValue = 0, TotalAssets = 0, DisposedAssets = 0, ByType = [] });
    }

    [Fact]
    public async Task GetSummary_UnauthorizedUser_GetsTheSameAnswerAsForTheList()
    {
        await SeedAssetAsync(OwnerId, "Asset");

        var list = () => service.GetAssetsAsync(StrangerId, OwnerId, new AssetListQuery());
        var summary = () => service.GetSummaryAsync(StrangerId, OwnerId);

        var expected = (await list.Should().ThrowAsync<NotFoundException>()).Which;
        var actual = (await summary.Should().ThrowAsync<NotFoundException>()).Which;
        actual.ErrorCode.Should().Be(expected.ErrorCode);
        actual.Message.Should().Be(expected.Message);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private async Task<Asset> SeedAssetAsync(
        Guid userId, string name,
        AssetType assetType = AssetType.BankAccount,
        bool isDisposed = false)
    {
        var asset = new Asset
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            Type = assetType,
            CurrentValue = 1000,
            IsDisposed = isDisposed,
            CreatedAt = DateTime.UtcNow
        };

        dbContext.Assets.Add(asset);
        await dbContext.SaveChangesAsync();
        return asset;
    }

    private async Task<DepreciableAsset> SeedDepreciableAssetAsync(
        Guid userId, string name,
        decimal purchasePrice, decimal salvageValue,
        int usefulLifeMonths, DateTimeOffset inServiceDate)
    {
        var asset = new DepreciableAsset
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            Type = AssetType.Vehicle,
            CurrentValue = purchasePrice,
            PurchasePrice = purchasePrice,
            DepreciationMethod = DepreciationMethod.StraightLine,
            SalvageValue = salvageValue,
            UsefulLifeMonths = usefulLifeMonths,
            InServiceDate = inServiceDate,
            CreatedAt = DateTime.UtcNow
        };

        dbContext.Assets.Add(asset);
        await dbContext.SaveChangesAsync();
        return asset;
    }
}
