using System.Diagnostics;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     EF Core implementation of <see cref="IAssetDisposalService"/>. The date, price and notes of a
///     disposal are never logged or added to telemetry.
/// </summary>
public partial class AssetDisposalService(
    ApplicationDbContext db,
    IAuthorizationService authorizationService,
    ILogger<AssetDisposalService> logger) : IAssetDisposalService
{
    public async Task<AssetDetailDto> DisposeAsync(
        Guid requestingUserId, Guid assetId, DisposeAssetRequest request, string expectedVersion)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityDisposeService);

        var result = await ChangeAsync(activity, requestingUserId, assetId, expectedVersion, asset =>
        {
            if (asset.IsDisposed)
                throw new ConflictException(AssetErrorCodes.AlreadyDisposed, "The asset is already disposed.");

            // A date without a time zone counts as UTC.
            var date = request.DisposalDate!.Value;
            DateTimeOffset disposalDate = date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : date;
            AssetDisposalDates.CheckDisposalDate(disposalDate, asset.PurchaseDate);

            asset.IsDisposed = true;
            asset.DisposalDate = disposalDate;
            asset.DisposalPrice = request.DisposalPrice.ToMoney();
            asset.DisposalNotes = request.DisposalNotes;
        });

        LogAssetDisposed(assetId, requestingUserId);
        return result;
    }

    public async Task<AssetDetailDto> RestoreAsync(Guid requestingUserId, Guid assetId, string expectedVersion)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityRestoreService);

        var result = await ChangeAsync(activity, requestingUserId, assetId, expectedVersion, asset =>
        {
            if (!asset.IsDisposed)
                throw new ConflictException(AssetErrorCodes.NotDisposed, "The asset is not disposed.");

            asset.IsDisposed = false;
            asset.DisposalDate = null;
            asset.DisposalPrice = null;
            asset.DisposalNotes = null;
        });

        LogAssetRestored(assetId, requestingUserId);
        return result;
    }

    private async Task<AssetDetailDto> ChangeAsync(
        Activity? activity, Guid requestingUserId, Guid assetId, string expectedVersion, Action<Asset> change)
    {
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            var asset = await db.LoadForChangeAsync(
                authorizationService, requestingUserId, assetId, expectedVersion);

            activity?.SetTag(AssetsTelemetry.TagAssetType, asset.Type.ToString());
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, asset.UserId);

            change(asset);
            asset.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangeAsync(logger, assetId);

            return asset.ToDetailDto();
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    [LoggerMessage(EventId = 2013, Level = LogLevel.Information, Message = "Asset {AssetId} disposed by user {UserId}")]
    private partial void LogAssetDisposed(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2014, Level = LogLevel.Information, Message = "Asset {AssetId} restored by user {UserId}")]
    private partial void LogAssetRestored(Guid assetId, Guid userId);
}
