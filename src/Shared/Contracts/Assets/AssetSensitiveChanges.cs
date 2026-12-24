using System.Text.Json;
using System.Text.Json.Serialization;
using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     The protected values an asset request changes. A field that is <c>null</c> keeps its value.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record AssetSensitiveChanges
{
    /// <summary>Account number, or the policy number of an insurance asset (max 100 characters).</summary>
    [MemoryPackOrder(0)]
    public SensitiveFieldChange? AccountNumber { get; init; }

    /// <summary>9-digit ABA routing number. Bank accounts only.</summary>
    [MemoryPackOrder(1)]
    public SensitiveFieldChange? RoutingNumber { get; init; }

    /// <summary>Employer Identification Number (XX-XXXXXXX). Businesses only.</summary>
    [MemoryPackOrder(2)]
    public SensitiveFieldChange? Ein { get; init; }

    /// <summary>17-character Vehicle Identification Number. Vehicles only.</summary>
    [MemoryPackOrder(3)]
    public SensitiveFieldChange? Vin { get; init; }

    /// <summary>JSON members this block does not define. Any is refused.</summary>
    [MemoryPackIgnore]
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedMembers { get; init; }
}
