using RajFinancial.Api.Services.Versioning;
using System.Diagnostics;
using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Authorization;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Functions.Assets;

/// <summary>
///     Azure Function endpoints for asset CRUD operations.
/// </summary>
/// <remarks>
///     <para>
///         <b>Route prefix:</b> <c>/api/assets</c>
///     </para>
///     <para>
///         <b>Authorization:</b> All endpoints require authentication. Three-tier authorization
///         (owner → DataAccessGrant → administrator) is enforced by <see cref="IAssetService"/>.
///     </para>
///     <para>
///         <b>Endpoints:</b>
///         <list type="bullet">
///             <item><c>GET    /api/assets</c>      — List assets, one page at a time</item>
///             <item><c>GET    /api/assets/summary</c> — Counts and totals</item>
///             <item><c>GET    /api/assets/{id}</c>  — Get asset detail by ID</item>
///             <item><c>GET    /api/assets/{id}/depreciation</c> — Yearly depreciation schedule</item>
///             <item><c>POST   /api/assets</c>      — Create a new asset</item>
///             <item><c>PUT    /api/assets/{id}</c>  — Update an existing asset</item>
///             <item><c>DELETE /api/assets/{id}</c>  — Delete an asset</item>
///         </list>
///         <see cref="AssetDisposalFunctions"/> has the endpoints that dispose of and restore an asset.
///     </para>
/// </remarks>
public partial class AssetFunctions(
    IAssetService assetService,
    ISerializationFactory serializationFactory,
    ILogger<AssetFunctions> logger)
{
    // Route values are URL-decoded and can carry CR/LF; they are never echoed in a message.
    private const string INVALID_ASSET_ID_MESSAGE = "Invalid asset ID format.";

    // =========================================================================
    // GET /api/assets
    // =========================================================================

    /// <summary>
    ///     Retrieves one page of a user's assets.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Query Parameters</b>, all optional. Any other name, a repeated name or an unsupported
    ///         value is a <c>400</c>.
    ///         <list type="bullet">
    ///             <item><c>ownerUserId</c> — The user whose assets to retrieve. Defaults to the authenticated user.</item>
    ///             <item><c>type</c> — Names or numbers of <see cref="AssetType"/>s, separated by commas.</item>
    ///             <item><c>disposed</c> — <c>false</c> (default, active assets), <c>true</c> or <c>all</c>.</item>
    ///             <item><c>sort</c> — <c>name</c> (default), <c>value</c> or <c>purchaseDate</c>; <c>-</c> in front for descending.</item>
    ///             <item><c>limit</c> — 1 to 200. Defaults to 50.</item>
    ///             <item><c>cursor</c> — <c>nextCursor</c> of the previous page.</item>
    ///         </list>
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="AssetPageDto"/>
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("GetAssets")]
    public async Task<HttpResponseData> GetAssets(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")]
        HttpRequestData req,
        FunctionContext context)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        var (requestedOwnerId, query) = AssetQueryString.ReadList(req);
        var ownerUserId = requestedOwnerId ?? userId;

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetList);
        if (!query.Types.IsAll)
            activity?.SetTag(AssetsTelemetry.TagAssetType, query.Types.ToString());

        try
        {
            LogFetchingAssets(ownerUserId, userId, query.Types, query.Disposed);

            var page = await assetService.GetAssetsAsync(userId, ownerUserId, query);

            // Tag owner.user.id only after the service call (which performs
            // authorization) succeeds, so denied requests don't leak the
            // requested owner id (user-supplied) into telemetry.
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, ownerUserId);
            activity?.SetTag(AssetsTelemetry.TagAssetsCount, page.Items.Length);
            LogAssetsReturned(page.Items.Length, ownerUserId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, page, serializationFactory);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // GET /api/assets/summary
    // =========================================================================

    /// <summary>
    ///     Counts and adds up a user's assets, with the same access rules as the list.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Query Parameters:</b> <c>ownerUserId</c>, as in the list.
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="PortfolioSummaryDto"/>. Money totals cover
    ///         active assets only.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("GetAssetSummary")]
    public async Task<HttpResponseData> GetAssetSummary(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets/summary")]
        HttpRequestData req,
        FunctionContext context)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        var ownerUserId = AssetQueryString.ReadSummary(req) ?? userId;

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetSummary);

        try
        {
            var summary = await assetService.GetSummaryAsync(userId, ownerUserId);

            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, ownerUserId);
            LogAssetSummaryReturned(ownerUserId, userId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, summary, serializationFactory);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // GET /api/assets/{id}
    // =========================================================================

    /// <summary>
    ///     Retrieves a single asset by ID with full details including depreciation,
    ///     disposal info, and beneficiary assignments.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="AssetDetailDto"/>
    ///     </para>
    ///     <para>
    ///         <b>Error:</b> <c>404 Not Found</c> if the asset does not exist.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("GetAssetById")]
    public async Task<HttpResponseData> GetAssetById(
        // The host takes the first route that matches, also when a later one is an exact match.
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets/{id:regex(^(?!summary$).*$)}")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE) { LogCode = "INVALID_ASSET_ID" };

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetById);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            LogFetchingAssetById(assetId, userId);

            var asset = await assetService.GetAssetByIdAsync(userId, assetId)
                        ?? throw NotFoundException.Asset(assetId);

            activity?.SetTag(AssetsTelemetry.TagAssetType, asset.Type.ToString());
            LogAssetByIdReturned(asset.Id, userId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, asset, serializationFactory, RecordVersion.ToEntityTag(asset.Version));
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // GET /api/assets/{id}/depreciation
    // =========================================================================

    /// <summary>
    ///     The depreciation of an asset year by year, with the access rules of the asset detail.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="DepreciationScheduleDto"/>
    ///     </para>
    ///     <para>
    ///         <b>Errors:</b> <c>404</c> as for the asset detail, and <c>422</c> when no schedule can be
    ///         calculated for the asset.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("GetAssetDepreciation")]
    public async Task<HttpResponseData> GetAssetDepreciation(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets/{id}/depreciation")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE) { LogCode = "INVALID_ASSET_ID" };

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetDepreciation);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            var schedule = await assetService.GetDepreciationScheduleAsync(userId, assetId)
                           ?? throw NotFoundException.Asset(assetId);

            LogDepreciationReturned(assetId, userId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, schedule, serializationFactory);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // POST /api/assets
    // =========================================================================

    /// <summary>
    ///     Creates a new asset for the authenticated user.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Request:</b> <see cref="CreateAssetRequest"/> (validated by
    ///         <see cref="Validators.CreateAssetRequestValidator"/>)
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>201 Created</c> with <see cref="AssetDto"/>
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("CreateAsset")]
    public async Task<HttpResponseData> CreateAsset(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "assets")]
        HttpRequestData req,
        FunctionContext context)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        var request = await context.GetValidatedBodyAsync<CreateAssetRequest>();

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityCreate);
        activity?.SetTag(AssetsTelemetry.TagOwnerUserId, userId);
        activity?.SetTag(AssetsTelemetry.TagAssetType, request.Type.ToString());

        try
        {
            LogCreatingAsset(userId, request.Type);

            var asset = await assetService.CreateAssetAsync(userId, request);

            activity?.SetTag(AssetsTelemetry.TagAssetId, asset.Id);
            LogAssetCreated(asset.Id, userId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.Created, asset, serializationFactory, RecordVersion.ToEntityTag(asset.Version));
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // PUT /api/assets/{id}
    // =========================================================================

    /// <summary>
    ///     Updates an existing asset.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Request:</b> <see cref="UpdateAssetRequest"/> (validated by
    ///         <see cref="Validators.UpdateAssetRequestValidator"/>)
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with updated <see cref="AssetDto"/>
    ///     </para>
    ///     <para>
    ///         <b>Error:</b> <c>404 Not Found</c> if the asset does not exist.
    ///     </para>
    ///     <para>
    ///         <b>Concurrency:</b> <c>If-Match</c> must hold the version the change is based on.
    ///         <c>428</c> when it is missing, <c>400</c> when it is malformed and <c>412</c> when the
    ///         asset has changed since.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("UpdateAsset")]
    public async Task<HttpResponseData> UpdateAsset(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "assets/{id}")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE) { LogCode = "INVALID_ASSET_ID" };

        var expectedVersion = VersionPreconditions.RequireAssetVersion(req);
        var request = await context.GetValidatedBodyAsync<UpdateAssetRequest>();

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityUpdate);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);
        activity?.SetTag(AssetsTelemetry.TagAssetType, request.Type.ToString());

        try
        {
            LogUpdatingAsset(assetId, userId, request.Type);

            var asset = await assetService.UpdateAssetAsync(userId, assetId, request, expectedVersion);

            LogAssetUpdated(assetId, userId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, asset, serializationFactory, RecordVersion.ToEntityTag(asset.Version));
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // DELETE /api/assets/{id}
    // =========================================================================

    /// <summary>
    ///     Deletes an asset by ID. Beneficiary assignments are removed first,
    ///     then the asset is hard-deleted.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Response:</b> <c>204 No Content</c>
    ///     </para>
    ///     <para>
    ///         <b>Error:</b> <c>404 Not Found</c> if the asset does not exist.
    ///     </para>
    ///     <para>
    ///         <b>Concurrency:</b> <c>If-Match</c> must hold the version the change is based on.
    ///         <c>428</c> when it is missing, <c>400</c> when it is malformed and <c>412</c> when the
    ///         asset has changed since.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("DeleteAsset")]
    public async Task<HttpResponseData> DeleteAsset(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "assets/{id}")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE) { LogCode = "INVALID_ASSET_ID" };

        var expectedVersion = VersionPreconditions.RequireAssetVersion(req);

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityDelete);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);

        try
        {
            LogDeletingAsset(assetId, userId);

            await assetService.DeleteAssetAsync(userId, assetId, expectedVersion);

            LogAssetDeleted(assetId, userId);

            return req.CreateResponse(HttpStatusCode.NoContent);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information,
        Message = "Fetching assets for owner {OwnerUserId} (requested by {UserId}, type={FilterType}, disposed={Disposed})")]
    private partial void LogFetchingAssets(Guid ownerUserId, Guid userId, AssetTypeFilter filterType, AssetDisposedFilter disposed);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Returned {Count} assets for owner {OwnerUserId}")]
    private partial void LogAssetsReturned(int count, Guid ownerUserId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Fetching asset {AssetId} for user {UserId}")]
    private partial void LogFetchingAssetById(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Information, Message = "Returned asset {AssetId} for user {UserId}")]
    private partial void LogAssetByIdReturned(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Information, Message = "Creating asset for user {UserId}: {AssetType}")]
    private partial void LogCreatingAsset(Guid userId, AssetType assetType);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Information, Message = "Asset {AssetId} created for user {UserId}")]
    private partial void LogAssetCreated(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Information, Message = "Updating asset {AssetId} for user {UserId}: {AssetType}")]
    private partial void LogUpdatingAsset(Guid assetId, Guid userId, AssetType assetType);

    [LoggerMessage(EventId = 2008, Level = LogLevel.Information, Message = "Asset {AssetId} updated by user {UserId}")]
    private partial void LogAssetUpdated(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2009, Level = LogLevel.Information, Message = "Deleting asset {AssetId} for user {UserId}")]
    private partial void LogDeletingAsset(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2010, Level = LogLevel.Information, Message = "Asset {AssetId} deleted by user {UserId}")]
    private partial void LogAssetDeleted(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2012, Level = LogLevel.Information, Message = "Returned the asset summary of owner {OwnerUserId} to {UserId}")]
    private partial void LogAssetSummaryReturned(Guid ownerUserId, Guid userId);

    [LoggerMessage(EventId = 2017, Level = LogLevel.Information, Message = "Returned the depreciation of asset {AssetId} to {UserId}")]
    private partial void LogDepreciationReturned(Guid assetId, Guid userId);
}
