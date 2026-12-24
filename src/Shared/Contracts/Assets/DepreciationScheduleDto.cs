using MemoryPack;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     The depreciation of one asset, year by year, as returned by
///     <c>GET /api/assets/{id}/depreciation</c>.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record DepreciationScheduleDto
{
    [MemoryPackOrder(0)]
    public required Guid AssetId { get; init; }

    [MemoryPackOrder(1)]
    public required DepreciationMethod Method { get; init; }

    /// <summary>The purchase price.</summary>
    [MemoryPackOrder(2)]
    public required double CostBasis { get; init; }

    /// <summary>The value depreciation stops at. 0 when the asset has none.</summary>
    [MemoryPackOrder(3)]
    public required double SalvageValue { get; init; }

    [MemoryPackOrder(4)]
    public required int UsefulLifeMonths { get; init; }

    /// <summary>The in-service date, or the purchase date when there is none.</summary>
    [MemoryPackOrder(5)]
    public required DateTime InServiceDate { get; init; }

    /// <summary>Set for a disposed asset; the schedule ends before its month.</summary>
    [MemoryPackOrder(6)]
    public DateTime? DisposalDate { get; init; }

    /// <summary>Depreciation booked up to now, as on the asset detail.</summary>
    [MemoryPackOrder(7)]
    public required double AccumulatedDepreciation { get; init; }

    /// <summary>Book value now, as on the asset detail.</summary>
    [MemoryPackOrder(8)]
    public required double BookValue { get; init; }

    /// <summary>One row for each calendar year, in order. At most 101.</summary>
    [MemoryPackOrder(9)]
    public required DepreciationYearDto[] Years { get; init; }
}
