using MemoryPack;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     Data transfer object for asset list/summary views.
/// </summary>
/// <remarks>
///     Used by <c>GET /api/assets</c> to return a collection of assets.
///     Does not include beneficiary assignments or full depreciation details —
///     use <see cref="AssetDetailDto"/> for single-asset views.
/// </remarks>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record AssetDto
{
    /// <summary>Unique identifier for the asset.</summary>
    [MemoryPackOrder(0)]
    public required Guid Id { get; init; }

    /// <summary>Display name of the asset.</summary>
    [MemoryPackOrder(1)]
    public required string Name { get; init; }

    /// <summary>Classification of the asset.</summary>
    [MemoryPackOrder(2)]
    public required AssetType Type { get; init; }

    /// <summary>Current value as entered by the user.</summary>
    [MemoryPackOrder(3)]
    public required double CurrentValue { get; init; }

    /// <summary>Original purchase price (cost basis).</summary>
    [MemoryPackOrder(4)]
    public double? PurchasePrice { get; init; }

    /// <summary>Date the asset was purchased.</summary>
    [MemoryPackOrder(5)]
    public DateTime? PurchaseDate { get; init; }

    /// <summary>Optional description or notes.</summary>
    [MemoryPackOrder(6)]
    public string? Description { get; init; }

    /// <summary>Physical location of the asset.</summary>
    [MemoryPackOrder(7)]
    public string? Location { get; init; }

    /// <summary>
    ///     Protected values in masked form. Never the full values; they are not part of any response.
    /// </summary>
    [MemoryPackOrder(8)]
    public AssetSensitiveDto Sensitive { get; init; } = new();

    /// <summary>Financial institution holding the asset.</summary>
    [MemoryPackOrder(9)]
    public string? InstitutionName { get; init; }

    /// <summary>Whether this asset supports depreciation (DepreciableAsset subtype).</summary>
    [MemoryPackOrder(10)]
    public required bool IsDepreciable { get; init; }

    /// <summary>Whether the asset has been disposed of.</summary>
    [MemoryPackOrder(11)]
    public required bool IsDisposed { get; init; }

    /// <summary>Whether this asset has any beneficiary assignments.</summary>
    [MemoryPackOrder(12)]
    public required bool HasBeneficiaries { get; init; }

    /// <summary>Date and time the asset was created.</summary>
    [MemoryPackOrder(13)]
    public required DateTime CreatedAt { get; init; }

    /// <summary>Date and time the asset was last updated.</summary>
    [MemoryPackOrder(14)]
    public DateTime? UpdatedAt { get; init; }

    /// <summary>Per-type metadata (vehicle details, real estate details, etc.).</summary>
    [MemoryPackOrder(15)]
    public IAssetMetadata? Metadata { get; init; }

    /// <summary>
    ///     Opaque version of the asset, equal to the <c>ETag</c> without its quotes. Send it quoted in
    ///     <c>If-Match</c> to change or delete the asset.
    /// </summary>
    [MemoryPackOrder(16)]
    public required string Version { get; init; }
}
