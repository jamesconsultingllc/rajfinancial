using System.Text.Json;
using System.Text.Json.Serialization;
using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     A change to one protected value of an asset.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record SensitiveFieldChange
{
    /// <summary>The operation. <see cref="SensitiveFieldOperation.Keep"/> when left out.</summary>
    [MemoryPackOrder(0)]
    public SensitiveFieldOperation Op { get; init; }

    /// <summary>
    ///     The new value. Required for <see cref="SensitiveFieldOperation.Replace"/> and not allowed
    ///     otherwise. A masked value is rejected.
    /// </summary>
    [MemoryPackOrder(1)]
    public string? Value { get; init; }

    /// <summary>JSON members this change does not define. Any is refused, except the ones a response has.</summary>
    [MemoryPackIgnore]
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedMembers { get; init; }

    /// <summary>Describes the operation only, so the value cannot reach a log through formatting.</summary>
    public override string ToString() => $"{nameof(SensitiveFieldChange)} {{ {nameof(Op)} = {Op} }}";
}
