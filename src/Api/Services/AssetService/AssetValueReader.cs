using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     EF Core implementation of <see cref="IAssetValueReader"/>.
/// </summary>
internal sealed class AssetValueReader(
    ApplicationDbContext db,
    IAuthorizationService authorizationService) : IAssetValueReader
{
    public async Task<AssetValuePage> GetOwnPageAsync(
        Guid userId, AssetType? type, int skip, int take, CancellationToken cancellationToken)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetValuePageService);
        if (type.HasValue)
            activity?.SetTag(AssetsTelemetry.TagAssetType, type.Value.ToString());

        try
        {
            await AuthorizeAsync(userId);
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, userId);

            var assets = db.Assets.AsNoTracking().Where(a => a.UserId == userId && !a.IsDisposed);
            if (type is { } wanted)
                assets = assets.Where(a => a.Type == wanted);

            var total = await assets.CountAsync(cancellationToken);
            if (skip >= total)
            {
                activity?.SetTag(AssetsTelemetry.TagAssetsCount, 0);
                return new AssetValuePage(total, []);
            }

            var rows = await assets
                .OrderByDescending(a => a.CurrentValue)
                .ThenBy(a => a.Id)
                .Skip(skip)
                .Take(take)
                .Select(a => new AssetValueRow(
                    a.Id, a.Type, a.CurrentValue, a.PurchaseDate, a.LastValuationDate, a.CreatedAt, a.UpdatedAt))
                .ToListAsync(cancellationToken);

            activity?.SetTag(AssetsTelemetry.TagAssetsCount, rows.Count);
            return new AssetValuePage(total, rows);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<AssetSummary> GetOwnSummaryAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetSummaryService);

        try
        {
            await AuthorizeAsync(userId);
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, userId);

            return await db.GetSummaryAsync(userId, cancellationToken);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    private async Task AuthorizeAsync(Guid userId)
    {
        var decision = await authorizationService.CheckAccessAsync(
            userId, userId, DataCategories.Assets, AccessType.Read);
        if (!decision.IsGranted)
            throw AssetAuthorizationDenials.Deny(userId, assetId: null);
    }
}
