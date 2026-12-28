using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Provides CRUD operations for user-owned assets with authorization enforcement.
/// </summary>
/// <remarks>
///     <para>
///         All operations enforce the three-tier authorization model via
///         <see cref="Authorization.IAuthorizationService"/>:
///         <list type="number">
///             <item><b>Owner:</b> The user owns the asset.</item>
///             <item><b>DataAccessGrant:</b> Another user has been granted access to the owner's assets.</item>
///             <item><b>Administrator:</b> Platform administrators have full access.</item>
///         </list>
///     </para>
///     <para>
///         <b>Depreciation:</b> Computed at read time by <see cref="DepreciationCalculator"/>,
///         not stored in the database. The <see cref="AssetDetailDto"/> includes computed fields
///         such as <c>AccumulatedDepreciation</c>, <c>BookValue</c>, and <c>MonthlyDepreciation</c>.
///     </para>
///     <para>
///         <b>Data Category:</b> <see cref="DataCategories.Assets"/>
///     </para>
/// </remarks>
public interface IAssetService
{
    /// <summary>
    ///     Retrieves one page of a user's assets.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="ownerUserId">The Entra Object ID of the asset owner.</param>
    /// <param name="query">Filters, order and page.</param>
    /// <exception cref="Middleware.ValidationException">The cursor cannot be used with this list.</exception>
    Task<AssetPageDto> GetAssetsAsync(Guid requestingUserId, Guid ownerUserId, AssetListQuery query);

    /// <summary>
    ///     Counts and adds up a user's assets, with the same access rules as the list. Money totals
    ///     cover active assets only; disposed assets are counted separately.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="ownerUserId">The Entra Object ID of the asset owner.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    Task<PortfolioSummaryDto> GetSummaryAsync(
        Guid requestingUserId, Guid ownerUserId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Retrieves a single asset by ID with full details including depreciation and beneficiaries.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="assetId">The unique identifier of the asset.</param>
    /// <returns>The detailed asset DTO, or null if not found.</returns>
    Task<AssetDetailDto?> GetAssetByIdAsync(Guid requestingUserId, Guid assetId);

    /// <summary>
    ///     The depreciation of an asset year by year, with the same access rules as
    ///     <see cref="GetAssetByIdAsync"/>. <c>null</c> when the asset does not exist.
    /// </summary>
    /// <exception cref="Middleware.Exception.BusinessRuleException">
    ///     No schedule can be calculated for the asset.
    /// </exception>
    Task<DepreciationScheduleDto?> GetDepreciationScheduleAsync(Guid requestingUserId, Guid assetId);

    /// <summary>
    ///     Creates a new asset for the authenticated user.
    /// </summary>
    /// <remarks>
    ///     Only the asset owner can create assets — advisors and administrators
    ///     cannot create assets on behalf of another user. The <paramref name="userId"/>
    ///     is both the requesting user and the owner.
    /// </remarks>
    /// <param name="userId">The Entra Object ID of the authenticated user (owner).</param>
    /// <param name="request">The asset creation request.</param>
    /// <returns>The created asset DTO with generated ID.</returns>
    Task<AssetDto> CreateAssetAsync(Guid userId, CreateAssetRequest request);

    /// <summary>
    ///     Updates an existing asset. Validates user ownership before applying changes.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="assetId">The unique identifier of the asset to update.</param>
    /// <param name="request">The updated asset data.</param>
    /// <param name="expectedVersion">The version the change is based on.</param>
    /// <returns>The updated asset DTO.</returns>
    /// <exception cref="Middleware.Exception.PreconditionException">
    ///     The asset is no longer at <paramref name="expectedVersion"/>.
    /// </exception>
    Task<AssetDto> UpdateAssetAsync(
        Guid requestingUserId, Guid assetId, UpdateAssetRequest request, string expectedVersion);

    /// <summary>
    ///     Deletes an asset. Removes beneficiary assignments first, then deletes the asset.
    ///     Validates user ownership before deletion.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="assetId">The unique identifier of the asset to delete.</param>
    /// <param name="expectedVersion">The version the change is based on.</param>
    /// <exception cref="Middleware.Exception.PreconditionException">
    ///     The asset is no longer at <paramref name="expectedVersion"/>.
    /// </exception>
    Task DeleteAssetAsync(Guid requestingUserId, Guid assetId, string expectedVersion);
}
