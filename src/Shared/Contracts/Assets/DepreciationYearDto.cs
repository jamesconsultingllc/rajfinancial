using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>One calendar year (UTC) of a depreciation schedule.</summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record DepreciationYearDto
{
    [MemoryPackOrder(0)]
    public required int Year { get; init; }

    /// <summary>Months booked in the year, 1 to 12.</summary>
    [MemoryPackOrder(1)]
    public required int Months { get; init; }

    [MemoryPackOrder(2)]
    public required double OpeningBookValue { get; init; }

    [MemoryPackOrder(3)]
    public required double Depreciation { get; init; }

    /// <summary>Depreciation from the start to the end of the year.</summary>
    [MemoryPackOrder(4)]
    public required double AccumulatedDepreciation { get; init; }

    [MemoryPackOrder(5)]
    public required double ClosingBookValue { get; init; }
}
