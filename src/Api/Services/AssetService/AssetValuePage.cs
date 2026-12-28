using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The type, value and dates of one asset, and nothing that describes it. It has no member for the
///     name, text, metadata or protected values, so the query behind it never loads them.
/// </summary>
internal sealed record AssetValueRow(
    Guid Id,
    AssetType Type,
    decimal CurrentValue,
    DateTimeOffset? PurchaseDate,
    DateTimeOffset? LastValuationDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>One page of <see cref="AssetValueRow"/>, and the number of assets on all pages.</summary>
internal sealed record AssetValuePage(int Total, IReadOnlyList<AssetValueRow> Assets);
