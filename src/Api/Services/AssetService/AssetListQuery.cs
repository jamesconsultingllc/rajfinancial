using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>Which assets a list returns by their disposal state.</summary>
public enum AssetDisposedFilter
{
    /// <summary>Only assets that are not disposed.</summary>
    Active,

    /// <summary>Only disposed assets.</summary>
    Disposed,

    /// <summary>Both.</summary>
    All
}

/// <summary>
///     The filters, order and page of an asset list.
/// </summary>
public sealed record AssetListQuery
{
    public const int DEFAULT_LIMIT = 50;
    public const int MAX_LIMIT = 200;

    /// <summary>Only assets of this type, or null for every type.</summary>
    public AssetType? Type { get; init; }

    public AssetDisposedFilter Disposed { get; init; } = AssetDisposedFilter.Active;

    public AssetSortBy SortBy { get; init; } = AssetSortBy.Name;

    /// <summary>Orders by <see cref="SortBy"/> descending instead of ascending.</summary>
    public bool Descending { get; init; }

    public int Limit { get; init; } = DEFAULT_LIMIT;

    /// <summary>The cursor of the previous page, or null for the first page.</summary>
    public string? Cursor { get; init; }
}
