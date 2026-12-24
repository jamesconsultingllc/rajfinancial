using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Marks assets as disposed and takes that back. The asset itself stays, with its ID and details.
///     The owner, a grantee with full access and an administrator may do both; for anyone else the
///     asset does not exist (ADR 0001).
/// </summary>
public interface IAssetDisposalService
{
    /// <summary>Marks an active asset as disposed.</summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="assetId">The unique identifier of the asset.</param>
    /// <param name="request">Date, price and notes of the disposal.</param>
    /// <param name="expectedVersion">The version the change is based on.</param>
    /// <exception cref="Middleware.Exception.PreconditionException">
    ///     The asset is no longer at <paramref name="expectedVersion"/>.
    /// </exception>
    /// <exception cref="Middleware.Exception.ConflictException">The asset is already disposed.</exception>
    /// <exception cref="Middleware.ValidationException">The date is before the purchase date.</exception>
    Task<AssetDetailDto> DisposeAsync(
        Guid requestingUserId, Guid assetId, DisposeAssetRequest request, string expectedVersion);

    /// <summary>
    ///     Makes a disposed asset active again. The date, price and notes of the disposal are removed.
    /// </summary>
    /// <param name="requestingUserId">The Entra Object ID of the user making the request.</param>
    /// <param name="assetId">The unique identifier of the asset.</param>
    /// <param name="expectedVersion">The version the change is based on.</param>
    /// <exception cref="Middleware.Exception.PreconditionException">
    ///     The asset is no longer at <paramref name="expectedVersion"/>.
    /// </exception>
    /// <exception cref="Middleware.Exception.ConflictException">The asset is not disposed.</exception>
    Task<AssetDetailDto> RestoreAsync(Guid requestingUserId, Guid assetId, string expectedVersion);
}
