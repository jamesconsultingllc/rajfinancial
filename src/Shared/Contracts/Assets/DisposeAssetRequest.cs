using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     Request body for <c>POST /api/assets/{id}/dispose</c>: how the asset was sold, given away or
///     otherwise disposed of.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record DisposeAssetRequest
{
    /// <summary>
    ///     Date of the disposal (required). It may not be before the purchase date or in the future.
    /// </summary>
    [MemoryPackOrder(0)]
    public DateTime? DisposalDate { get; init; }

    /// <summary>What was received for the asset (must be >= 0). Leave it out when there was no price.</summary>
    [MemoryPackOrder(1)]
    public double? DisposalPrice { get; init; }

    /// <summary>Optional notes (max 2000 characters).</summary>
    [MemoryPackOrder(2)]
    public string? DisposalNotes { get; init; }
}
