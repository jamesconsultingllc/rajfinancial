using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>The column a list of assets is ordered by. The numbers are part of the cursor.</summary>
public enum AssetSortBy
{
    Name = 0,
    CurrentValue = 1,
    PurchaseDate = 2
}

/// <summary>The sort columns of the last asset of a page.</summary>
internal sealed record AssetPosition(Guid Id, string Name, decimal CurrentValue, DateTimeOffset? PurchaseDate);

/// <summary>
///     The order of an asset list, and the assets that follow a position in that order. Assets that are
///     equal in the sort column are ordered by ID, in the same direction. Assets without a purchase date
///     come last when sorted by it, in both directions.
/// </summary>
internal static class AssetSortOrder
{
    public static IQueryable<Asset> InOrder(this IQueryable<Asset> assets, AssetSortBy sortBy, bool descending) =>
        (sortBy, descending) switch
        {
            (AssetSortBy.Name, false) => assets.OrderBy(a => a.Name).ThenBy(a => a.Id),
            (AssetSortBy.Name, true) => assets.OrderByDescending(a => a.Name).ThenByDescending(a => a.Id),
            (AssetSortBy.CurrentValue, false) => assets.OrderBy(a => a.CurrentValue).ThenBy(a => a.Id),
            (AssetSortBy.CurrentValue, true) =>
                assets.OrderByDescending(a => a.CurrentValue).ThenByDescending(a => a.Id),
            (AssetSortBy.PurchaseDate, false) =>
                assets.OrderBy(a => a.PurchaseDate == null).ThenBy(a => a.PurchaseDate).ThenBy(a => a.Id),
            (AssetSortBy.PurchaseDate, true) =>
                assets.OrderBy(a => a.PurchaseDate == null)
                    .ThenByDescending(a => a.PurchaseDate)
                    .ThenByDescending(a => a.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(sortBy))
        };

    public static IQueryable<Asset> After(
        this IQueryable<Asset> assets, AssetPosition last, AssetSortBy sortBy, bool descending)
    {
        var (id, name, value, date) = last;
        return (sortBy, descending) switch
        {
            (AssetSortBy.Name, false) => assets.Where(a =>
                string.Compare(a.Name, name) > 0 || (a.Name == name && a.Id.CompareTo(id) > 0)),
            (AssetSortBy.Name, true) => assets.Where(a =>
                string.Compare(a.Name, name) < 0 || (a.Name == name && a.Id.CompareTo(id) < 0)),
            (AssetSortBy.CurrentValue, false) => assets.Where(a =>
                a.CurrentValue > value || (a.CurrentValue == value && a.Id.CompareTo(id) > 0)),
            (AssetSortBy.CurrentValue, true) => assets.Where(a =>
                a.CurrentValue < value || (a.CurrentValue == value && a.Id.CompareTo(id) < 0)),

            // Past the last dated asset there are only the undated ones, by ID.
            (AssetSortBy.PurchaseDate, false) when date is null => assets.Where(a =>
                a.PurchaseDate == null && a.Id.CompareTo(id) > 0),
            (AssetSortBy.PurchaseDate, true) when date is null => assets.Where(a =>
                a.PurchaseDate == null && a.Id.CompareTo(id) < 0),
            // Not ==, which the in-memory provider answers false for one moment written with two offsets.
            (AssetSortBy.PurchaseDate, false) => assets.Where(a =>
                a.PurchaseDate == null || a.PurchaseDate > date || (a.PurchaseDate >= date && a.Id.CompareTo(id) > 0)),
            (AssetSortBy.PurchaseDate, true) => assets.Where(a =>
                a.PurchaseDate == null || a.PurchaseDate < date || (a.PurchaseDate <= date && a.Id.CompareTo(id) < 0)),
            _ => throw new ArgumentOutOfRangeException(nameof(sortBy))
        };
    }
}
