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

namespace RajFinancial.Api.Functions.Assets;

/// <summary>
///     Endpoints that dispose of an asset and restore it.
/// </summary>
/// <remarks>
///     Both need <c>If-Match</c> with the version the change is based on, like every other change to an
///     asset: <c>428</c> when it is missing, <c>400</c> when it is malformed and <c>412</c> when the
///     asset has changed since. Both answer <c>404</c> to a caller without write access (ADR 0001).
/// </remarks>
public partial class AssetDisposalFunctions(
    IAssetDisposalService disposalService,
    ISerializationFactory serializationFactory,
    ILogger<AssetDisposalFunctions> logger)
{
    private const string INVALID_ASSET_ID_MESSAGE = "Invalid asset ID format.";

    /// <summary>
    ///     Marks an asset as disposed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Request Body:</b> <see cref="DisposeAssetRequest"/>, validated via
    ///         <see cref="Validators.DisposeAssetRequestValidator"/>
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="AssetDetailDto"/>, or
    ///         <c>409 Conflict</c> when the asset is already disposed.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("DisposeAsset")]
    public async Task<HttpResponseData> DisposeAsset(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "assets/{id}/dispose")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var (userId, assetId, expectedVersion) = ReadTarget(req, context, id);
        var request = await context.GetValidatedBodyAsync<DisposeAssetRequest>();

        using var activity = StartActivity(AssetsTelemetry.ActivityDispose, assetId);

        try
        {
            LogDisposingAsset(assetId, userId);

            var asset = await disposalService.DisposeAsync(userId, assetId, request, expectedVersion);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, asset, serializationFactory, RecordVersion.ToEntityTag(asset.Version));
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    /// <summary>
    ///     Makes a disposed asset active again and removes the date, price and notes of the disposal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>Request Body:</b> none
    ///     </para>
    ///     <para>
    ///         <b>Response:</b> <c>200 OK</c> with <see cref="AssetDetailDto"/>, or
    ///         <c>409 Conflict</c> when the asset is not disposed.
    ///     </para>
    /// </remarks>
    [RequireAuthentication]
    [Function("RestoreAsset")]
    public async Task<HttpResponseData> RestoreAsset(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "assets/{id}/restore")]
        HttpRequestData req,
        FunctionContext context,
        string id)
    {
        var (userId, assetId, expectedVersion) = ReadTarget(req, context, id);

        using var activity = StartActivity(AssetsTelemetry.ActivityRestore, assetId);

        try
        {
            LogRestoringAsset(assetId, userId);

            var asset = await disposalService.RestoreAsync(userId, assetId, expectedVersion);

            return await context.CreateSerializedResponseAsync(
                req, HttpStatusCode.OK, asset, serializationFactory, RecordVersion.ToEntityTag(asset.Version));
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    private static (Guid UserId, Guid AssetId, string ExpectedVersion) ReadTarget(
        HttpRequestData req, FunctionContext context, string id)
    {
        var userId = context.GetUserIdAsGuid()
                     ?? throw new UnauthorizedException("User ID not found");

        // The ID comes from the URL and can carry CR/LF; it is never echoed in the message.
        if (!Guid.TryParse(id, out var assetId))
            throw new ValidationException(INVALID_ASSET_ID_MESSAGE) { LogCode = "INVALID_ASSET_ID" };

        return (userId, assetId, VersionPreconditions.RequireAssetVersion(req));
    }

    private static Activity? StartActivity(string name, Guid assetId)
    {
        var activity = AssetsTelemetry.ActivitySource.StartActivity(name);
        activity?.SetTag(AssetsTelemetry.TagAssetId, assetId);
        return activity;
    }

    [LoggerMessage(EventId = 2015, Level = LogLevel.Information, Message = "Disposing of asset {AssetId} for user {UserId}")]
    private partial void LogDisposingAsset(Guid assetId, Guid userId);

    [LoggerMessage(EventId = 2016, Level = LogLevel.Information, Message = "Restoring asset {AssetId} for user {UserId}")]
    private partial void LogRestoringAsset(Guid assetId, Guid userId);
}
