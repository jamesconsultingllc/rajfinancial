using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     Counts and totals of <c>GET /api/assets/summary</c>. Disposed assets have their own count and are
///     part of nothing else.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record PortfolioSummaryDto
{
    /// <summary>Sum of the current values of the active assets.</summary>
    [MemoryPackOrder(0)]
    public required double TotalValue { get; init; }

    /// <summary>Number of active assets.</summary>
    [MemoryPackOrder(1)]
    public required int TotalAssets { get; init; }

    /// <summary>Number of disposed assets.</summary>
    [MemoryPackOrder(2)]
    public required int DisposedAssets { get; init; }

    /// <summary>The active assets by type, in the order of the type. Types without any are left out.</summary>
    [MemoryPackOrder(3)]
    public required AssetTypeSummaryDto[] ByType { get; init; }
}
