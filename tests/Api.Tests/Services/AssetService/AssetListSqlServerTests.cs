using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Middleware;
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
///     Paging and totals on SQL Server, whose order of names and GUIDs differs from .NET's. All values
///     are synthetic.
/// </summary>
public sealed class AssetListSqlServerTests(SqlServerTestDatabase database) : IClassFixture<SqlServerTestDatabase>
{
    private readonly Guid ownerId = Guid.NewGuid();
    private readonly Guid otherId = Guid.NewGuid();

    [SqlServerFact]
    public async Task Pages_return_every_asset_once_also_when_names_are_the_same()
    {
        // SQL Server treats "same", "Same" and "Same " as the same name.
        var ids = await SeedAsync(ownerId, "Same", "same", "Same ", "Same", "Same", "Alpha", "Éclair", "Zulu", "O'Neil", "");
        await SeedAsync(otherId, "Same", "Alpha");

        foreach (var limit in new[] { 1, 3, 9, 10, 11 })
        {
            var ascending = await ReadAllAsync(new AssetListQuery { Limit = limit });
            var descending = await ReadAllAsync(new AssetListQuery { Limit = limit, Descending = true });

            ascending.Select(a => a.Id).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(ids);
            descending.Select(a => a.Id).Should().Equal(ascending.Select(a => a.Id).Reverse());
        }
    }

    [SqlServerFact]
    public async Task Value_and_date_sorts_page_exactly_over_equal_and_missing_values()
    {
        var early = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        // The last date is the same moment as the first, written with another time zone offset.
        DateTimeOffset?[] dates = [early, early, early.AddTicks(1), null, null, null, early.ToOffset(TimeSpan.FromHours(5))];
        decimal[] values = [10.01m, 10.01m, 10m, 10.01m, 0m, 9999999999999999.99m, 9999999999999999.98m];
        await AddOwnerAsync(ownerId);
        var assets = dates.Select((date, index) =>
        {
            var asset = NewAsset(ownerId, "Same", AssetType.Other, values[index]);
            asset.PurchaseDate = date;
            return asset;
        }).ToArray();
        await using (var db = database.NewContext())
        {
            db.Assets.AddRange(assets);
            await db.SaveChangesAsync();
        }

        foreach (var sortBy in new[] { AssetSortBy.CurrentValue, AssetSortBy.PurchaseDate })
        {
            foreach (var descending in new[] { false, true })
            {
                var query = new AssetListQuery { SortBy = sortBy, Descending = descending };
                var whole = (await ListAsync(query)).Items;
                whole.Select(a => a.Id).Should().BeEquivalentTo(assets.Select(a => a.Id));
                if (sortBy == AssetSortBy.PurchaseDate)
                    whole.TakeLast(3).Should().OnlyContain(a => a.PurchaseDate == null);

                var keys = whole
                    .Where(a => sortBy == AssetSortBy.CurrentValue || a.PurchaseDate != null)
                    .Select(a => assets.Single(seed => seed.Id == a.Id))
                    .Select(a => sortBy == AssetSortBy.CurrentValue ? a.CurrentValue : a.PurchaseDate!.Value.UtcTicks);
                if (descending)
                    keys.Should().BeInDescendingOrder();
                else
                    keys.Should().BeInAscendingOrder();

                for (var limit = 1; limit <= assets.Length; limit++)
                {
                    var paged = await ReadAllAsync(query with { Limit = limit });
                    paged.Select(a => a.Id).Should().Equal(whole.Select(a => a.Id), "{0} {1} by {2}", sortBy, descending, limit);
                }
            }
        }
    }

    [SqlServerFact]
    public async Task Changes_between_two_pages_do_not_repeat_or_skip_the_other_assets()
    {
        await SeedAsync(ownerId, "B", "D", "F", "H");
        var first = await ListAsync(new AssetListQuery { Limit = 2 });

        await SeedAsync(ownerId, "A", "C", "E");
        await using (var db = database.NewContext())
        {
            await db.Assets.Where(a => a.UserId == ownerId && a.Name == "B").ExecuteDeleteAsync();
        }

        var second = await ListAsync(new AssetListQuery { Limit = 10, Cursor = first.NextCursor });

        first.Items.Select(a => a.Name).Should().Equal("B", "D");
        second.Items.Select(a => a.Name).Should().Equal("E", "F", "H");
        second.NextCursor.Should().BeNull();
    }

    [SqlServerFact]
    public async Task A_cursor_is_refused_when_its_asset_changed_or_belongs_to_another_owner()
    {
        await SeedAsync(ownerId, "A", "B", "C");
        await SeedAsync(otherId, "A", "B", "C");
        var cursor = (await ListAsync(new AssetListQuery { Limit = 2 })).NextCursor;

        await ShouldRefuseAsync(otherId, new AssetListQuery { Cursor = cursor });
        await ShouldRefuseAsync(ownerId, new AssetListQuery { Cursor = cursor, Descending = true });

        await using (var db = database.NewContext())
        {
            await db.Assets.Where(a => a.UserId == ownerId && a.Name == "B")
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Name, "Z"));
        }

        await ShouldRefuseAsync(ownerId, new AssetListQuery { Cursor = cursor });
    }

    [SqlServerFact]
    public async Task Filters_apply_to_every_page()
    {
        await SeedAsync(ownerId, "A", "B", "C", "D");
        await using (var db = database.NewContext())
        {
            await db.Assets.Where(a => a.UserId == ownerId && a.Name != "B")
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.IsDisposed, true));
        }

        var disposed = await ReadAllAsync(new AssetListQuery { Limit = 1, Disposed = AssetDisposedFilter.Disposed });
        var active = await ReadAllAsync(new AssetListQuery { Limit = 1 });

        disposed.Select(a => a.Name).Should().Equal("A", "C", "D");
        active.Select(a => a.Name).Should().Equal("B");
    }

    [SqlServerFact]
    public async Task Several_types_are_filtered_in_the_database_on_every_page()
    {
        await AddOwnerAsync(ownerId);
        await using (var db = database.NewContext())
        {
            db.Assets.AddRange(
                NewAsset(ownerId, "A", AssetType.BankAccount, 1m),
                NewAsset(ownerId, "B", AssetType.Other, 1m),
                NewAsset(ownerId, "C", AssetType.Vehicle, 1m),
                NewAsset(ownerId, "D", AssetType.Other, 1m));
            await db.SaveChangesAsync();
        }

        var found = await ReadAllAsync(new AssetListQuery
        {
            Limit = 1, Types = AssetTypeFilter.Of(AssetType.Vehicle, AssetType.BankAccount)
        });

        found.Select(a => a.Name).Should().Equal("A", "C");
    }

    [SqlServerFact]
    public async Task The_summary_is_grouped_in_the_database_and_leaves_disposed_assets_out_of_the_totals()
    {
        await AddOwnerAsync(ownerId);
        await AddOwnerAsync(otherId);
        await using (var db = database.NewContext())
        {
            db.Assets.AddRange(
                NewAsset(ownerId, "A", AssetType.BankAccount, 0.1m),
                NewAsset(ownerId, "B", AssetType.BankAccount, 0.2m),
                NewAsset(ownerId, "C", AssetType.Vehicle, 1000.25m),
                NewAsset(ownerId, "D", AssetType.Vehicle, 5000m, isDisposed: true),
                NewAsset(ownerId, "E", AssetType.Other, 7m, isDisposed: true),
                NewAsset(otherId, "F", AssetType.BankAccount, 9999m));
            await db.SaveChangesAsync();
        }

        var summary = await RunAsync(ownerId, s => s.GetSummaryAsync(ownerId, ownerId));

        summary.Should().BeEquivalentTo(new PortfolioSummaryDto
        {
            TotalValue = 1000.55, TotalAssets = 3, DisposedAssets = 2,
            ByType =
            [
                new AssetTypeSummaryDto { Type = AssetType.Vehicle, Count = 1, TotalValue = 1000.25 },
                new AssetTypeSummaryDto { Type = AssetType.BankAccount, Count = 2, TotalValue = 0.3 }
            ]
        }, options => options.WithStrictOrdering());
    }

    [SqlServerFact]
    public async Task A_value_page_holds_the_owners_active_assets_largest_value_first()
    {
        await AddOwnerAsync(ownerId);
        await AddOwnerAsync(otherId);
        var valued = new DateTimeOffset(2025, 4, 6, 12, 0, 0, TimeSpan.Zero);
        var car = NewAsset(ownerId, "A", AssetType.Vehicle, 10m);
        car.LastValuationDate = valued;
        car.PurchaseDate = valued.AddYears(-1);
        var assets = new[]
        {
            NewAsset(ownerId, "Z", AssetType.BankAccount, 10m), car, NewAsset(ownerId, "M", AssetType.Vehicle, 3m),
        };
        await using (var db = database.NewContext())
        {
            db.Assets.AddRange(assets);
            db.Assets.AddRange(
                NewAsset(ownerId, "D", AssetType.Vehicle, 99m, isDisposed: true),
                NewAsset(otherId, "O", AssetType.Vehicle, 50m));
            await db.SaveChangesAsync();
        }

        var first = await ReadValuesAsync(null, 0, 2);
        var second = await ReadValuesAsync(null, 2, 2);
        var vehicles = await ReadValuesAsync(AssetType.Vehicle, 0, 25);
        var past = await ReadValuesAsync(null, int.MaxValue, 25);

        first.Total.Should().Be(3);
        first.Assets.Select(a => a.CurrentValue).Should().Equal(10m, 10m);
        first.Assets.Concat(second.Assets).Select(a => a.Id).Should().BeEquivalentTo(assets.Select(a => a.Id));
        vehicles.Total.Should().Be(2);
        vehicles.Assets.Select(a => a.Id).Should().Equal(car.Id, assets[2].Id);
        vehicles.Assets[0].Should().BeEquivalentTo(new
        {
            car.Id, car.Type, car.CurrentValue, car.PurchaseDate, car.LastValuationDate, car.CreatedAt, car.UpdatedAt,
        }, options => options.Using<DateTimeOffset>(c => c.Subject.Should().BeCloseTo(c.Expectation, TimeSpan.FromMilliseconds(1)))
            .WhenTypeIs<DateTimeOffset>());
        past.Should().BeEquivalentTo(new AssetValuePage(3, []));
    }

    private async Task ShouldRefuseAsync(Guid userId, AssetListQuery query)
    {
        var act = () => RunAsync(userId, s => s.GetAssetsAsync(userId, userId, query));

        (await act.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.CursorInvalid);
    }

    private async Task<List<AssetDto>> ReadAllAsync(AssetListQuery query)
    {
        var assets = new List<AssetDto>();
        do
        {
            var page = await ListAsync(query);
            page.Items.Length.Should().BeInRange(1, query.Limit);
            assets.AddRange(page.Items);
            query = query with { Cursor = page.NextCursor };
        }
        while (query.Cursor is not null);

        return assets;
    }

    private Task<AssetPageDto> ListAsync(AssetListQuery query) =>
        RunAsync(ownerId, s => s.GetAssetsAsync(ownerId, ownerId, query));

    private async Task<Guid[]> SeedAsync(Guid userId, params string[] names)
    {
        await AddOwnerAsync(userId);
        await using var db = database.NewContext();
        var assets = names.Select(name => NewAsset(userId, name, AssetType.Other, 1)).ToArray();
        db.Assets.AddRange(assets);
        await db.SaveChangesAsync();
        return assets.Select(a => a.Id).ToArray();
    }

    private async Task AddOwnerAsync(Guid userId)
    {
        await using var db = database.NewContext();
        if (await db.UserProfiles.AnyAsync(u => u.Id == userId))
            return;

        db.UserProfiles.Add(new UserProfileEntity { Id = userId, Email = $"{userId:N}@example.test", DisplayName = "Test Owner" });
        await db.SaveChangesAsync();
    }

    private static Asset NewAsset(Guid userId, string name, AssetType type, decimal value, bool isDisposed = false) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, Name = name, Type = type, CurrentValue = value,
        IsDisposed = isDisposed, CreatedAt = DateTimeOffset.UtcNow
    };

    private async Task<AssetValuePage> ReadValuesAsync(AssetType? type, int skip, int take)
    {
        await using var db = database.NewContext();
        return await new AssetValueReader(db, OwnerOnly(ownerId))
            .GetOwnPageAsync(ownerId, type, skip, take, CancellationToken.None);
    }

    private static IAuthorizationService OwnerOnly(Guid userId)
    {
        var authorization = new Mock<IAuthorizationService>();
        authorization
            .Setup(a => a.CheckAccessAsync(userId, userId, DataCategories.Assets, AccessType.Read))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));
        return authorization.Object;
    }

    private async Task<T> RunAsync<T>(Guid userId, Func<AssetServiceImpl, Task<T>> action)
    {
        await using var db = database.NewContext();
        return await action(new AssetServiceImpl(
            db,
            OwnerOnly(userId),
            new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()),
            NullLogger<AssetServiceImpl>.Instance));
    }
}
