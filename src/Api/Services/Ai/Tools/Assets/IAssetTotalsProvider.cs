using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

/// <summary>Count and value of one owner's assets of one type, disposed assets left out.</summary>
internal sealed record AssetTypeTotal(AssetType Type, int Count, decimal Value);

/// <summary>
/// Totals of one owner's assets by type. The asset summary being built for the API replaces
/// <see cref="AssetListTotalsProvider"/> behind this interface.
/// </summary>
internal interface IAssetTotalsProvider
{
    Task<IReadOnlyList<AssetTypeTotal>> GetTotalsByTypeAsync(Guid ownerUserId);
}

/// <summary>Adds up the owner's asset list in memory.</summary>
internal sealed class AssetListTotalsProvider(IAssetService assets) : IAssetTotalsProvider
{
    public async Task<IReadOnlyList<AssetTypeTotal>> GetTotalsByTypeAsync(Guid ownerUserId) =>
        (await assets.AllOwnAssetsAsync(ownerUserId))
            .GroupBy(a => a.Type)
            .OrderBy(group => group.Key)
            .Select(group => new AssetTypeTotal(
                group.Key, group.Count(), group.Sum(a => AssetReadTools.Money(a.CurrentValue))))
            .ToList();
}

internal static class AssetListPages
{
    /// <summary>Every asset of <paramref name="owner"/>, read as the owner, page by page.</summary>
    public static async Task<List<AssetDto>> AllOwnAssetsAsync(
        this IAssetService assets, Guid owner, AssetType? type = null)
    {
        var all = new List<AssetDto>();
        var query = new AssetListQuery { Type = type, Limit = AssetListQuery.MAX_LIMIT };
        while (true)
        {
            var page = await assets.GetAssetsAsync(owner, owner, query);
            all.AddRange(page.Items);
            if (page.NextCursor is null)
            {
                return all;
            }

            query = query with { Cursor = page.NextCursor };
        }
    }
}
