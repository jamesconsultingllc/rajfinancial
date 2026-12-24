using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Loads and saves one asset for a change that is based on a version. Every change to a stored
///     asset goes through both methods, so none can overwrite a change it has not seen.
/// </summary>
internal static partial class AssetChanges
{
    private const string VERSION_STALE_MESSAGE = "The asset has changed since it was read. Reload it and try again.";

    /// <summary>
    ///     Loads the asset for a change by <paramref name="requestingUserId"/>. Access is decided before
    ///     the version is compared, so a caller without write access cannot tell a stale version from a
    ///     missing asset (ADR 0001).
    /// </summary>
    /// <exception cref="NotFoundException">The asset is missing, or the caller may not change it.</exception>
    /// <exception cref="PreconditionException">The asset is not at <paramref name="expectedVersion"/>.</exception>
    public static async Task<Asset> LoadForChangeAsync(
        this ApplicationDbContext db,
        IAuthorizationService authorizationService,
        Guid requestingUserId,
        Guid assetId,
        string expectedVersion)
    {
        var asset = await db.Assets.FirstOrDefaultAsync(a => a.Id == assetId)
                    ?? throw NotFoundException.Asset(assetId);

        var decision = await authorizationService.CheckAccessAsync(
            requestingUserId, asset.UserId, DataCategories.Assets, AccessType.Full);
        if (!decision.IsGranted)
            throw AssetAuthorizationDenials.Deny(asset.UserId, assetId);

        return AssetVersion.Format(asset.RowVersion) == expectedVersion ? asset : throw Stale();
    }

    /// <summary>
    ///     Saves the change. The row version that <see cref="LoadForChangeAsync"/> read is part of the
    ///     statement, so a change made in between is reported as a stale version too.
    /// </summary>
    /// <exception cref="PreconditionException">The asset has changed since it was loaded.</exception>
    public static async Task SaveChangeAsync(this ApplicationDbContext db, ILogger logger, Guid assetId)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            LogAssetConcurrentChange(logger, ex, assetId);
            throw Stale();
        }
    }

    /// <summary>
    ///     Writes the depreciation details of a request. An asset that stops being depreciable loses its
    ///     details.
    /// </summary>
    public static void SetDepreciation(this DepreciableAsset asset, UpdateAssetRequest request, bool isDepreciable)
    {
        asset.DepreciationMethod = isDepreciable ? request.DepreciationMethod!.Value : DepreciationMethod.None;
        asset.SalvageValue = isDepreciable ? request.SalvageValue.ToMoney() : null;
        asset.UsefulLifeMonths = isDepreciable ? request.UsefulLifeMonths : null;
        asset.InServiceDate = isDepreciable ? request.InServiceDate : null;
    }

    private static PreconditionException Stale() => new(AssetErrorCodes.VersionStale, VERSION_STALE_MESSAGE);

    [LoggerMessage(
        EventId = 2010,
        Level = LogLevel.Warning,
        Message = "Asset {AssetId} was changed by another request while it was being saved")]
    private static partial void LogAssetConcurrentChange(ILogger logger, Exception exception, Guid assetId);
}
