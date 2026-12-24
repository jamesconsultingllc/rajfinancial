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
///             <item><c>GET    /api/assets</c>      — List assets with optional filters</item>
///             <item><c>GET    /api/assets/{id}</c>  — Get asset detail by ID</item>
///             <item><c>POST   /api/assets</c>      — Create a new asset</item>
///             <item><c>PUT    /api/assets/{id}</c>  — Update an existing asset</item>
///             <item><c>DELETE /api/assets/{id}</c>  — Delete an asset</item>
///         </list>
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
    ///     Retrieves all assets for a user, with optional filtering.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Query Parameters:</b>
    ///         <list type="bullet">
    ///             <item><c>ownerUserId</c> — Optional. The user whose assets to retrieve. Defaults to the authenticated user.</item>
    ///             <item><c>type</c> — Optional. Filter by <see cref="AssetType"/> (integer or string value).</item>
    ///             <item><c>includeDisposed</c> — Optional. Include disposed assets. Defaults to <c>false</c>.</item>
    ///         </list>
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <c>IReadOnlyList&lt;AssetDto&gt;</c>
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

        var ownerUserId = ParseOwnerUserId(req) ?? userId;
        var filterType = ParseAssetType(req);
        var includeDisposed = ParseBool(req, "includeDisposed");

        using var activity = AssetsTelemetry.ActivitySource.StartActivity(AssetsTelemetry.ActivityGetList);
        if (filterType.HasValue)
            activity?.SetTag(AssetsTelemetry.TagAssetType, filterType.Value.ToString());

        try
        {
            LogFetchingAssets(ownerUserId, userId, filterType, includeDisposed);

            var assets = await assetService.GetAssetsAsync(userId, ownerUserId, filterType, includeDisposed);

            // Tag owner.user.id only after the service call (which performs
            // authorization) succeeds, so denied requests don't leak the
            // requested owner id (user-supplied) into telemetry.
            activity?.SetTag(AssetsTelemetry.TagOwnerUserId, ownerUserId);
            activity?.SetTag(AssetsTelemetry.TagAssetsCount, assets.Count);
            LogAssetsReturned(assets.Count, ownerUserId);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, assets, serializationFactory);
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
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets/{id}")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE);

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
                req, HttpStatusCode.OK, asset, serializationFactory, AssetVersion.ToEntityTag(asset.Version));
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
                req, HttpStatusCode.Created, asset, serializationFactory, AssetVersion.ToEntityTag(asset.Version));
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
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE);

        var expectedVersion = AssetPreconditions.RequireVersion(req);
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
                req, HttpStatusCode.OK, asset, serializationFactory, AssetVersion.ToEntityTag(asset.Version));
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
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE);

        var expectedVersion = AssetPreconditions.RequireVersion(req);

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

    // =========================================================================
    // Query Parameter Helpers
    // =========================================================================

    /// <summary>
    ///     Parses the <c>ownerUserId</c> query parameter.
    /// </summary>
    private static Guid? ParseOwnerUserId(HttpRequestData req)
    {
        var value = req.Query["ownerUserId"];
        return Guid.TryParse(value, out var parsed) ? parsed : null;
    }

    /// <summary>
    ///     Parses the <c>type</c> query parameter as an <see cref="AssetType"/> enum.
    /// </summary>
    private static AssetType? ParseAssetType(HttpRequestData req)
    {
        var value = req.Query["type"];
        if (value is null) return null;

        // Support both integer and string enum values
        if (int.TryParse(value, out var intValue) && Enum.IsDefined(typeof(AssetType), intValue))
            return (AssetType)intValue;

        if (Enum.TryParse<AssetType>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;

        return null;
    }

    /// <summary>
    ///     Parses a boolean query parameter. Returns false if not present or not parseable.
    /// </summary>
    private static bool ParseBool(HttpRequestData req, string name)
    {
        var value = req.Query[name];
        return bool.TryParse(value, out var parsed) && parsed;
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information,
        Message = "Fetching assets for owner {OwnerUserId} (requested by {UserId}, type={FilterType}, includeDisposed={IncludeDisposed})")]
    private partial void LogFetchingAssets(Guid ownerUserId, Guid userId, AssetType? filterType, bool includeDisposed);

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
}
