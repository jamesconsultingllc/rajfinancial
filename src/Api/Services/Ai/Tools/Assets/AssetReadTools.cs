using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

/// <summary>
/// Read-only tools over the signed-in caller's own assets. No tool takes an owner: it comes
/// only from <see cref="VerifiedCaller"/>, and the asset services are only ever asked for the caller's
/// records as the caller, so a grant or an administrator role widens nothing here.
/// </summary>
internal static class AssetReadTools
{
    internal const int PageSize = 25;

    internal static async Task<AssetAiList> ListAsync(
        VerifiedCaller caller, IServiceProvider services, string? assetType = null, int? page = null,
        CancellationToken cancellationToken = default)
    {
        var type = ParseType(assetType);
        var number = Math.Max(page ?? 1, 1);
        var skip = (int)Math.Min((long)(number - 1) * PageSize, int.MaxValue);

        var own = await services.GetRequiredService<IAssetValueReader>()
            .GetOwnPageAsync(caller.ObjectId, type, skip, PageSize, cancellationToken);

        var pageCount = (own.Total + PageSize - 1) / PageSize;
        var items = own.Assets
            .Select(a => new AssetAiListItem(
                a.Id.ToString(), a.Type.ToString(), a.CurrentValue, Date(a.PurchaseDate), Date(a.LastValuationDate),
                Date(a.CreatedAt)!, Date(a.UpdatedAt)))
            .ToList();

        return new AssetAiList(own.Total, number, pageCount, items);
    }

    internal static async Task<AssetAiSummary> SummaryAsync(
        VerifiedCaller caller, IServiceProvider services, CancellationToken cancellationToken)
    {
        var owner = caller.ObjectId;
        var summary = await Service(services).GetSummaryAsync(owner, owner, cancellationToken);

        return new AssetAiSummary(
            summary.TotalAssets,
            Money(summary.TotalValue),
            summary.ByType
                .Select(t => new AssetAiTypeTotal(t.Type.ToString(), t.Count, Money(t.TotalValue)))
                .ToList());
    }

    private static decimal Money(double value) => Math.Round((decimal)value, 2);

    private static string? Date(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IAssetService Service(IServiceProvider services) => services.GetRequiredService<IAssetService>();

    /// <summary>A type by its name; anything else is an error, so a bad filter never widens a list.</summary>
    private static AssetType? ParseType(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return Enum.GetValues<AssetType>()
            .Where(type => string.Equals(type.ToString(), name, StringComparison.OrdinalIgnoreCase))
            .Select(type => (AssetType?)type)
            .FirstOrDefault()
            // The value is not repeated: it came from the model.
            ?? throw new ArgumentException("assetType is not a known asset type.", nameof(name));
    }
}
