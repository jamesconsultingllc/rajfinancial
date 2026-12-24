using System.Text.Json.Serialization;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     What an asset request does to one protected value.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SensitiveFieldOperation
{
    /// <summary>Leave the stored value as it is. The default.</summary>
    [JsonStringEnumMemberName("keep")]
    Keep = 0,

    /// <summary>Store the value sent with the operation.</summary>
    [JsonStringEnumMemberName("replace")]
    Replace = 1,

    /// <summary>Remove the stored value.</summary>
    [JsonStringEnumMemberName("clear")]
    Clear = 2
}
