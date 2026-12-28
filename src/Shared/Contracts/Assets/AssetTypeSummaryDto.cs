using MemoryPack;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     Count and total of the active assets of one type.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record AssetTypeSummaryDto
{
    /// <summary>The asset type.</summary>
    [MemoryPackOrder(0)]
    public required AssetType Type { get; init; }

    /// <summary>Number of active assets of the type.</summary>
    [MemoryPackOrder(1)]
    public required int Count { get; init; }

    /// <summary>Sum of their current values.</summary>
    [MemoryPackOrder(2)]
    public required double TotalValue { get; init; }
}
