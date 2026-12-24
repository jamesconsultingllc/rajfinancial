using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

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
