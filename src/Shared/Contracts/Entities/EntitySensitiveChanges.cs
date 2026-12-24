using System.Text.Json;
using System.Text.Json.Serialization;
using MemoryPack;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Shared.Contracts.Entities;

/// <summary>
///     The protected values an entity request changes. A field that is <c>null</c> keeps its value.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record EntitySensitiveChanges
{
    /// <summary>Employer Identification Number (XX-XXXXXXX). Businesses and trusts only.</summary>
    [MemoryPackOrder(0)]
    public SensitiveFieldChange? Ein { get; init; }

    /// <summary>JSON members this block does not define. Any is refused.</summary>
    [MemoryPackIgnore]
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedMembers { get; init; }
}
