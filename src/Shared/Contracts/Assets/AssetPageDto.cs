using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     One page of <c>GET /api/assets</c>.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record AssetPageDto
{
    /// <summary>The assets of this page, in the requested order.</summary>
    [MemoryPackOrder(0)]
    public required AssetDto[] Items { get; init; }

    /// <summary>
    ///     Opaque cursor of the next page, or null on the last page. Send it as <c>cursor</c> with the
    ///     same filters and sort.
    /// </summary>
    [MemoryPackOrder(1)]
    public string? NextCursor { get; init; }
}
