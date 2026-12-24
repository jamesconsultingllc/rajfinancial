using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     A protected value as responses show it.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record SensitiveValueDto
{
    /// <summary>Whether a value is stored.</summary>
    [MemoryPackOrder(0)]
    public bool HasValue { get; init; }

    /// <summary>
    ///     The masked value, for example <c>••••1234</c>. <c>null</c> when nothing is stored. A value no
    ///     longer than its visible suffix is masked completely.
    /// </summary>
    [MemoryPackOrder(1)]
    public string? Masked { get; init; }
}
