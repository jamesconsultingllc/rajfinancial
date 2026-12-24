using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Counts and totals of one owner's assets, in exact amounts. Disposed assets have their own count
///     and are part of nothing else.
/// </summary>
internal sealed record AssetSummary(
    decimal TotalValue, int TotalAssets, int DisposedAssets, IReadOnlyList<AssetTypeSummary> ByType);

/// <summary>The active assets of one type.</summary>
internal sealed record AssetTypeSummary(AssetType Type, int Count, decimal TotalValue);
