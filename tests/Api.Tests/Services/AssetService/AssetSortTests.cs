using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Api.Data.Interceptors;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Every sort of the asset list, page by page, over equal and missing sort values. The order on SQL
///     Server is covered by <see cref="AssetListSqlServerTests"/>. All values are synthetic.
/// </summary>
public sealed class AssetSortTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Early = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Late = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Guid ownerId = Guid.NewGuid();
    private readonly ApplicationDbContext db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        // A cursor holds the row version, which only the database or this interceptor fills in.
        .AddInterceptors(new InMemoryRowVersionInterceptor())
        .Options);
    private readonly List<Asset> seeded;

    public AssetSortTests()
    {
        seeded =
        [
            NewAsset("Delta", 10.01m, Late),
            NewAsset("Alpha", 10.01m, null),
            NewAsset("Alpha", 10m, Early),
            NewAsset("Charlie", 10.01m, Early),
            NewAsset("Bravo", 0m, null),
            NewAsset("Echo", 999m, Late),
            NewAsset("Alpha", 10m, null),
            // The same moment as Early, written with another time zone offset.
            NewAsset("Foxtrot", 5m, Early.ToOffset(TimeSpan.FromHours(5)))
        ];
    }

    public async Task InitializeAsync()
    {
        db.Assets.AddRange(seeded);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => db.DisposeAsync().AsTask();

    public static TheoryData<int, bool> EverySort()
    {
        var sorts = new TheoryData<int, bool>();
        foreach (var sortBy in Enum.GetValues<AssetSortBy>())
        {
            sorts.Add((int)sortBy, false);
            sorts.Add((int)sortBy, true);
        }

        return sorts;
    }

    [Theory]
    [MemberData(nameof(EverySort))]
    public async Task Pages_of_any_size_return_every_asset_once_in_order(int sort, bool descending)
    {
        var sortBy = (AssetSortBy)sort;
        var expected = Expected(sortBy, descending);

        for (var limit = 1; limit <= seeded.Count + 1; limit++)
        {
            var query = new AssetListQuery { SortBy = sortBy, Descending = descending, Limit = limit };
            var ids = new List<Guid>();
            do
            {
                var (rows, next) = await db.GetPageAsync(ownerId, query);
                rows.Should().HaveCountLessThanOrEqualTo(limit);
                ids.AddRange(rows.Select(r => r.Id));
                next?.Should().MatchRegex("^[A-Za-z0-9_-]{35}$", "the cursor holds no value, date or name");
                query = query with { Cursor = next };
            }
            while (query.Cursor is not null);

            ids.Should().Equal(expected, "pages of {0} must not repeat or skip an asset", limit);
        }
    }

    [Theory]
    [MemberData(nameof(EverySort))]
    public async Task A_cursor_is_refused_with_any_other_sort(int sort, bool descending)
    {
        var query = new AssetListQuery { SortBy = (AssetSortBy)sort, Descending = descending, Limit = 1 };
        var (_, cursor) = await db.GetPageAsync(ownerId, query);

        foreach (var other in EverySort().Select(s => query with { SortBy = (AssetSortBy)(int)s[0], Descending = (bool)s[1] }))
        {
            var act = () => db.GetPageAsync(ownerId, other with { Cursor = cursor });

            if (other == query)
                await act.Should().NotThrowAsync();
            else
                (await act.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.CursorInvalid);
        }
    }

    [Theory]
    [MemberData(nameof(EverySort))]
    public void Every_sort_and_its_next_page_translate_to_SQL_Server(int sort, bool descending)
    {
        using var sql = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=unused.invalid").Options);
        var sortBy = (AssetSortBy)sort;

        foreach (var date in new DateTimeOffset?[] { Early, null })
        {
            var text = sql.Assets
                .After(new AssetPosition(Guid.NewGuid(), "Name", 1m, date), sortBy, descending)
                .InOrder(sortBy, descending)
                .ToQueryString();

            text.Should().Contain("ORDER BY").And.Contain("WHERE");
        }
    }

    // Missing dates last in both directions, equal sort values by ID in the direction of the sort.
    private Guid[] Expected(AssetSortBy sortBy, bool descending)
    {
        Comparison<Asset> compare = (x, y) =>
        {
            if (sortBy == AssetSortBy.PurchaseDate && (x.PurchaseDate is null) != (y.PurchaseDate is null))
                return x.PurchaseDate is null ? 1 : -1;

            var result = sortBy switch
            {
                AssetSortBy.Name => string.Compare(x.Name, y.Name, StringComparison.Ordinal),
                AssetSortBy.CurrentValue => x.CurrentValue.CompareTo(y.CurrentValue),
                _ => Nullable.Compare(x.PurchaseDate, y.PurchaseDate)
            };
            if (result == 0)
                result = x.Id.CompareTo(y.Id);

            return descending ? -result : result;
        };

        var ordered = seeded.ToList();
        ordered.Sort(compare);
        return ordered.Select(a => a.Id).ToArray();
    }

    private Asset NewAsset(string name, decimal value, DateTimeOffset? purchaseDate) => new()
    {
        Id = Guid.NewGuid(), UserId = ownerId, Name = name, Type = AssetType.Other, CurrentValue = value,
        PurchaseDate = purchaseDate, CreatedAt = DateTimeOffset.UtcNow
    };
}
