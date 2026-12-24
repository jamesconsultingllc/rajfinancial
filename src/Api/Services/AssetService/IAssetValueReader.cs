using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Reads a user's own assets as values only. It takes one user, who is both requester and owner:
///     there is no way to read another owner's assets through it.
/// </summary>
internal interface IAssetValueReader
{
    /// <summary>
    ///     Reads part of the user's active assets, largest value first and then by ID, so that the order
    ///     says nothing about names.
    /// </summary>
    /// <param name="userId">The Entra Object ID of the authenticated user (owner).</param>
    /// <param name="type">Only assets of this type, or null for every type.</param>
    /// <param name="skip">How many assets to leave out from the start.</param>
    /// <param name="take">The most assets to return.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    Task<AssetValuePage> GetOwnPageAsync(
        Guid userId, AssetType? type, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Counts and adds up the user's assets in exact amounts.</summary>
    /// <param name="userId">The Entra Object ID of the authenticated user (owner).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    Task<AssetSummary> GetOwnSummaryAsync(Guid userId, CancellationToken cancellationToken);
}
