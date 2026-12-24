// ============================================================================
// RAJ Financial - Asset Service Implementation
// ============================================================================
// EF Core implementation of IAssetService with three-tier authorization.
// Handles CRUD operations for Asset and DepreciableAsset entities,
// mapping to/from DTOs and computing depreciation at read time.
// ============================================================================

using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     EF Core implementation of <see cref="IAssetService"/>.
/// </summary>
public partial class AssetService(
    ApplicationDbContext db,
    IAuthorizationService authorizationService,
    AssetSensitiveValues sensitiveValues,
    ILogger<AssetService> logger) : IAssetService
{
    public async Task<AssetPageDto> GetAssetsAsync(Guid requestingUserId, Guid ownerUserId, AssetListQuery query)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetListService);
        if (query.Type.HasValue)
            activity?.SetTag(AssetsTelemetry.TagAssetType, query.Type.Value.ToString());

        try
        {
            await AuthorizeReadAsync(requestingUserId, ownerUserId, assetId: null);

            // Tag owner.user.id only after authorization succeeds so denied
            // requests don't leak the requested owner id (user-supplied) into
            // telemetry.
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, ownerUserId);

            var (rows, nextCursor) = await db.GetPageAsync(ownerUserId, query);

            activity?.SetTag(AssetsTelemetry.TagAssetsCount, rows.Count);
            return new AssetPageDto
            {
                Items = rows.Select(a => LogIfUnreadable(a.ToDto(), a.MetadataJson)).ToArray(),
                NextCursor = nextCursor
            };
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<PortfolioSummaryDto> GetSummaryAsync(Guid requestingUserId, Guid ownerUserId)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetSummaryService);

        try
        {
            await AuthorizeReadAsync(requestingUserId, ownerUserId, assetId: null);
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, ownerUserId);

            return await db.GetSummaryAsync(ownerUserId);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<AssetDetailDto?> GetAssetByIdAsync(Guid requestingUserId, Guid assetId)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetByIdService);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            var asset = await db.Assets
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assetId);

            if (asset is null)
                return null;

            await AuthorizeReadAsync(requestingUserId, asset.UserId, asset.Id);

            activity?.SetTag(AssetsTelemetry.TagAssetType, asset.Type.ToString());

            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, asset.UserId);

            var detail = asset.ToDetailDto();
            LogIfUnreadable(asset.Id, asset.MetadataJson, detail.Metadata);
            return detail;
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<DepreciationScheduleDto?> GetDepreciationScheduleAsync(Guid requestingUserId, Guid assetId)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetDepreciationService);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            var asset = await db.Assets
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assetId);

            if (asset is null)
                return null;

            // Before anything is said about the asset, also that it does not depreciate.
            await AuthorizeReadAsync(requestingUserId, asset.UserId, asset.Id);

            activity?.SetTag(AssetsTelemetry.TagAssetType, asset.Type.ToString());
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, asset.UserId);

            return asset.ToDepreciationScheduleDto();
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<AssetDto> CreateAssetAsync(Guid userId, CreateAssetRequest request)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityCreateService);
        activity?.SetTag(AssetsTelemetry.TagOwnerUserId, userId);
        activity?.SetTag(AssetsTelemetry.TagAssetType, request.Type.ToString());

        try
        {
            var isDepreciable = request.DepreciationMethod.HasValue
                                && request.DepreciationMethod != DepreciationMethod.None;

            Asset asset = isDepreciable
                ? new DepreciableAsset
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Name = request.Name,
                    Type = request.Type,
                    CurrentValue = request.CurrentValue.ToMoney(),
                    PurchasePrice = request.PurchasePrice.ToMoney(),
                    PurchaseDate = request.PurchaseDate,
                    Description = request.Description,
                    Location = request.Location,
                    InstitutionName = request.InstitutionName,
                    MarketValue = request.MarketValue.ToMoney(),
                    LastValuationDate = request.LastValuationDate,
                    CreatedAt = DateTimeOffset.UtcNow,
                    DepreciationMethod = request.DepreciationMethod!.Value,
                    SalvageValue = request.SalvageValue.ToMoney(),
                    UsefulLifeMonths = request.UsefulLifeMonths,
                    InServiceDate = request.InServiceDate
                }
                : new Asset
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Name = request.Name,
                    Type = request.Type,
                    CurrentValue = request.CurrentValue.ToMoney(),
                    PurchasePrice = request.PurchasePrice.ToMoney(),
                    PurchaseDate = request.PurchaseDate,
                    Description = request.Description,
                    Location = request.Location,
                    InstitutionName = request.InstitutionName,
                    MarketValue = request.MarketValue.ToMoney(),
                    LastValuationDate = request.LastValuationDate,
                    CreatedAt = DateTimeOffset.UtcNow
                };

            asset.MetadataJson = AssetMetadataJson.Serialize(request.Metadata);
            sensitiveValues.Apply(asset, request.Sensitive);

            db.Assets.Add(asset);
            await db.SaveChangesAsync();

            activity?.SetTag(AssetsTelemetry.TagAssetId, asset.Id);
            LogAssetCreated(asset.Id, userId);

            return asset.ToDto();
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task<AssetDto> UpdateAssetAsync(
        Guid requestingUserId, Guid assetId, UpdateAssetRequest request, string expectedVersion)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityUpdateService);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);
        activity?.SetTag(AssetsTelemetry.TagAssetType, request.Type.ToString());

        try
        {
            var asset = await db.LoadForChangeAsync(
                authorizationService, requestingUserId, assetId, expectedVersion);

            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, asset.UserId);

            AssetDisposalDates.CheckPurchaseDate(request.PurchaseDate, asset.DisposalDate);

            // Metadata that is left out stays as it is, unless it belongs to an earlier asset type.
            var keepsMetadata = request.Metadata is null && request.Type == asset.Type;

            var toDepreciable = request.DepreciationMethod.HasValue
                                && request.DepreciationMethod != DepreciationMethod.None;
            var isSwitch = toDepreciable != asset is DepreciableAsset;
            if (isSwitch)
                asset = AssetTypeSwitcher.Begin(db, asset, toDepreciable);

            asset.Name = request.Name;
            asset.Type = request.Type;
            asset.CurrentValue = request.CurrentValue.ToMoney();
            asset.PurchasePrice = request.PurchasePrice.ToMoney();
            asset.PurchaseDate = request.PurchaseDate;
            asset.Description = request.Description;
            asset.Location = request.Location;
            asset.InstitutionName = request.InstitutionName;
            asset.MarketValue = request.MarketValue.ToMoney();
            asset.LastValuationDate = request.LastValuationDate;
            asset.UpdatedAt = DateTimeOffset.UtcNow;
            if (!keepsMetadata)
                asset.MetadataJson = AssetMetadataJson.Serialize(request.Metadata);
            sensitiveValues.Apply(asset, request.Sensitive);

            if (asset is DepreciableAsset depreciable)
            {
                // An asset that stops being depreciable loses its depreciation details.
                depreciable.DepreciationMethod = toDepreciable ? request.DepreciationMethod!.Value : DepreciationMethod.None;
                depreciable.SalvageValue = toDepreciable ? request.SalvageValue.ToMoney() : null;
                depreciable.UsefulLifeMonths = toDepreciable ? request.UsefulLifeMonths : null;
                depreciable.InServiceDate = toDepreciable ? request.InServiceDate : null;
            }

            await db.SaveChangeAsync(logger, assetId);

            if (isSwitch)
            {
                AssetTypeSwitcher.Complete(db, asset);
                LogAssetTypeChanged(assetId, toDepreciable, asset.UserId);
            }

            LogAssetUpdated(assetId, requestingUserId);

            return LogIfUnreadable(asset.ToDto(), asset.MetadataJson) with { IsDepreciable = toDepreciable };
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    public async Task DeleteAssetAsync(Guid requestingUserId, Guid assetId, string expectedVersion)
    {
        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityDeleteService);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            var asset = await db.LoadForChangeAsync(
                authorizationService, requestingUserId, assetId, expectedVersion);

            activity?.SetTag(AssetsTelemetry.TagAssetType, asset.Type.ToString());

            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, asset.UserId);

            db.Assets.Remove(asset);
            await db.SaveChangeAsync(logger, assetId);

            LogAssetDeleted(assetId, requestingUserId);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    private AssetDto LogIfUnreadable(AssetDto asset, string? metadataJson)
    {
        LogIfUnreadable(asset.Id, metadataJson, asset.Metadata);
        return asset;
    }

    /// <summary>Logs the ID of an asset whose stored metadata could not be read, and nothing of the metadata.</summary>
    private void LogIfUnreadable(Guid assetId, string? metadataJson, IAssetMetadata? metadata)
    {
        if (metadataJson is not null && metadata is null)
            LogAssetMetadataUnreadable(assetId);
    }

    // =========================================================================
    // Authorization helpers
    // =========================================================================

    /// <summary>
    ///     Checks read access for <paramref name="requestingUserId"/> against
    ///     <paramref name="ownerUserId"/>. On deny, throws <see cref="NotFoundException"/>
    ///     to prevent IDOR enumeration (OWASP A01) — see ADR 0001.
    /// </summary>
    /// <param name="assetId">
    ///     The id of the asset being authorized. Required for per-resource calls
    ///     (GetById/Update/Delete) so the deny payload is byte-identical to the
    ///     missing-asset payload (<c>NotFoundException.Asset(id)</c>). Pass
    ///     <see langword="null"/> for collection-scope calls (list endpoints),
    ///     where there is no resource id and the deny is shaped as a missing
    ///     owner.
    /// </param>
    private async Task AuthorizeReadAsync(Guid requestingUserId, Guid ownerUserId, Guid? assetId)
    {
        var decision = await authorizationService.CheckAccessAsync(
            requestingUserId, ownerUserId, DataCategories.Assets, AccessType.Read);

        if (!decision.IsGranted)
            throw AssetAuthorizationDenials.Deny(ownerUserId, assetId);
    }

    // =========================================================================
    // Source-generated logging (EventId 2000-2999)
    // =========================================================================

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "Asset {AssetId} created for user {UserId}")]
    private partial void LogAssetCreated(Guid assetId, Guid userId);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Information,
        Message = "Asset {AssetId} updated by user {UserId}")]
    private partial void LogAssetUpdated(Guid assetId, Guid userId);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "Asset {AssetId} deleted by user {UserId}")]
    private partial void LogAssetDeleted(Guid assetId, Guid userId);

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Information,
        Message = "Asset {AssetId} type changed (depreciable={IsDepreciable}) for user {UserId}")]
    private partial void LogAssetTypeChanged(Guid assetId, bool isDepreciable, Guid userId);

    [LoggerMessage(
        EventId = 2011,
        Level = LogLevel.Warning,
        Message = "The stored metadata of asset {AssetId} could not be read. The asset is returned without it.")]
    private partial void LogAssetMetadataUnreadable(Guid assetId);
}
