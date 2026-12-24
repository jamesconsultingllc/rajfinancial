using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The columns a list of assets reads. It has no member for the protected values, so a list query
///     never loads them.
/// </summary>
internal sealed record AssetSummaryRow
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required AssetType Type { get; init; }
    public required decimal CurrentValue { get; init; }
    public decimal? PurchasePrice { get; init; }
    public DateTimeOffset? PurchaseDate { get; init; }
    public string? Description { get; init; }
    public string? Location { get; init; }
    public string? ProtectedValueSuffixes { get; init; }
    public string? InstitutionName { get; init; }
    public required bool IsDepreciable { get; init; }
    public required bool IsDisposed { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? MetadataJson { get; init; }
    public required byte[] RowVersion { get; init; }
}
