using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The list and summary queries over the assets of one owner. The caller checks access first.
/// </summary>
internal static class AssetQueries
{
    private const string CURSOR_INVALID_MESSAGE =
        "The cursor is not valid, or the asset it points to has changed. Start again from the first page.";

    /// <summary>
    ///     Reads one page in the order (Name, Id), and the cursor of the next page if there is one.
    ///     Changes to other assets between two pages never make a page repeat or skip an asset that
    ///     did not change.
    /// </summary>
    /// <exception cref="ValidationException">The cursor cannot be used with this list.</exception>
    public static async Task<(List<AssetSummaryRow> Rows, string? NextCursor)> GetPageAsync(
        this ApplicationDbContext db, Guid ownerUserId, AssetListQuery query)
    {
        var owned = db.Assets.AsNoTracking().Where(a => a.UserId == ownerUserId);

        var assets = owned;
        if (!query.Types.IsAll)
        {
            var types = query.Types.Types.ToList();
            assets = assets.Where(a => types.Contains(a.Type));
        }
        if (query.Disposed != AssetDisposedFilter.All)
        {
            var isDisposed = query.Disposed == AssetDisposedFilter.Disposed;
            assets = assets.Where(a => a.IsDisposed == isDisposed);
        }

        if (query.Cursor is not null)
        {
            var (name, id) = await FindPositionAsync(owned, query.Cursor, query.Descending);
            assets = query.Descending
                ? assets.Where(a => string.Compare(a.Name, name) < 0 || (a.Name == name && a.Id.CompareTo(id) < 0))
                : assets.Where(a => string.Compare(a.Name, name) > 0 || (a.Name == name && a.Id.CompareTo(id) > 0));
        }

        assets = query.Descending
            ? assets.OrderByDescending(a => a.Name).ThenByDescending(a => a.Id)
            : assets.OrderBy(a => a.Name).ThenBy(a => a.Id);

        // One more than the page, to know whether another page follows.
        var rows = await assets.Take(query.Limit + 1).Select(AssetMapper.SummaryProjection).ToListAsync();
        if (rows.Count <= query.Limit)
            return (rows, null);

        rows.RemoveAt(query.Limit);
        var last = rows[^1];
        return (rows, new AssetCursor(query.Descending, last.Id, AssetVersion.Format(last.RowVersion)).Encode());
    }

    /// <summary>
    ///     Counts and adds up the assets in the database, one row per type and disposal state.
    /// </summary>
    public static async Task<PortfolioSummaryDto> GetSummaryAsync(this ApplicationDbContext db, Guid ownerUserId)
    {
        var groups = await db.Assets
            .AsNoTracking()
            .Where(a => a.UserId == ownerUserId)
            .GroupBy(a => new { a.Type, a.IsDisposed })
            .Select(g => new { g.Key.Type, g.Key.IsDisposed, Count = g.Count(), Total = g.Sum(a => a.CurrentValue) })
            .ToListAsync();

        var active = groups.Where(g => !g.IsDisposed).OrderBy(g => g.Type).ToList();
        return new PortfolioSummaryDto
        {
            TotalValue = active.Sum(g => g.Total).FromMoney(),
            TotalAssets = active.Sum(g => g.Count),
            DisposedAssets = groups.Where(g => g.IsDisposed).Sum(g => g.Count),
            ByType = active
                .Select(g => new AssetTypeSummaryDto { Type = g.Type, Count = g.Count, TotalValue = g.Total.FromMoney() })
                .ToArray()
        };
    }

    // A cursor whose asset was changed or deleted no longer marks a known position, so it is refused
    // instead of silently skipping assets.
    private static async Task<(string Name, Guid Id)> FindPositionAsync(
        IQueryable<Asset> owned, string text, bool descending)
    {
        if (AssetCursor.TryDecode(text, out var cursor) && cursor.Descending == descending)
        {
            var last = await owned
                .Where(a => a.Id == cursor.AssetId)
                .Select(a => new { a.Name, a.Id, a.RowVersion })
                .SingleOrDefaultAsync();
            if (last is not null && AssetVersion.Format(last.RowVersion) == cursor.Version)
                return (last.Name, last.Id);
        }

        throw new ValidationException(
            CURSOR_INVALID_MESSAGE,
            new Dictionary<string, object> { ["cursor"] = new List<string> { CURSOR_INVALID_MESSAGE } })
        {
            ErrorCode = AssetErrorCodes.CursorInvalid
        };
    }
}
