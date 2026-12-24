using System.Globalization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

/// <summary>
/// Read-only tools over the signed-in caller's own assets. No tool takes an owner: it always
/// comes from the request context, and the asset service is only ever asked for the caller's
/// records as the caller, so a grant or an administrator role widens nothing here.
/// </summary>
internal static class AssetReadTools
{
    internal const int PageSize = 25;

    internal static async Task<AssetAiList> ListAsync(
        AIFunctionArguments arguments, string? assetType = null, int? page = null)
    {
        var caller = Caller(arguments);
        var type = ParseType(assetType);

        var own = await Service(arguments).GetAssetsAsync(caller, caller, type);

        var number = Math.Max(page ?? 1, 1);
        var pageCount = (own.Count + PageSize - 1) / PageSize;
        // Ordered by value so that the order says nothing about names.
        var items = own
            .OrderByDescending(a => a.CurrentValue)
            .ThenBy(a => a.Id)
            .Skip((int)Math.Min((long)(number - 1) * PageSize, own.Count))
            .Take(PageSize)
            .Select(a => new AssetAiListItem(
                a.Id.ToString(), a.Type.ToString(), Money(a.CurrentValue), Date(a.PurchaseDate), Date(a.UpdatedAt)))
            .ToList();

        return new AssetAiList(own.Count, number, pageCount, items);
    }

    internal static async Task<AssetAiLookup> GetAsync(AIFunctionArguments arguments, string reference)
    {
        var caller = Caller(arguments);
        var missing = new AssetAiLookup(false, null);
        if (!Guid.TryParse(reference, out var id))
        {
            return missing;
        }

        // Ownership is settled before the asset is read: the detail read alone would also
        // return an asset that a grant or a role lets the caller see.
        var service = Service(arguments);
        if (!(await service.GetAssetsAsync(caller, caller)).Any(a => a.Id == id))
        {
            return missing;
        }

        var asset = await service.GetAssetByIdAsync(caller, id);
        return asset is null
            ? missing
            : new AssetAiLookup(true, new AssetAiDetail(
                asset.Id.ToString(),
                asset.Type.ToString(),
                Money(asset.CurrentValue),
                Date(asset.PurchaseDate),
                Date(asset.LastValuationDate),
                Date(asset.CreatedAt)!,
                Date(asset.UpdatedAt)));
    }

    internal static async Task<AssetAiSummary> SummaryAsync(AIFunctionArguments arguments)
    {
        var caller = Caller(arguments);

        var totals = await arguments.Services!.GetRequiredService<IAssetTotalsProvider>()
            .GetTotalsByTypeAsync(caller);

        return new AssetAiSummary(
            totals.Sum(t => t.Count),
            totals.Sum(t => t.Value),
            totals.Select(t => new AssetAiTypeTotal(t.Type.ToString(), t.Count, t.Value)).ToList());
    }

    internal static decimal Money(double value) => Math.Round((decimal)value, 2);

    private static string? Date(DateTime? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IAssetService Service(AIFunctionArguments arguments) =>
        arguments.Services!.GetRequiredService<IAssetService>();

    private static Guid Caller(AIFunctionArguments arguments)
    {
        var context = AiSafetyArgumentReader.ResolveRequestContext(arguments, "assets", AiToolScopes.Assets);
        return CallerObjectIdVerifier.TryGetCallerId(context.Principal, context.CallerSubjectHash, out var caller)
            ? caller
            : throw new InvalidOperationException("The asset tools need a signed-in caller.");
    }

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
