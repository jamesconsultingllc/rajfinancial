using System.Text.Json;
using System.Text.Json.Serialization;

namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     One text per protected field. Used for the full values and, separately, for the visible
///     suffixes. A field without a value is <c>null</c> and is left out of the JSON.
/// </summary>
internal sealed record SensitiveValueSet
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>A set without any value.</summary>
    public static SensitiveValueSet Empty { get; } = new();

    public string? AccountNumber { get; init; }

    public string? RoutingNumber { get; init; }

    public string? Ein { get; init; }

    public string? Vin { get; init; }

    /// <summary>Reads a set from JSON. <c>null</c> gives <see cref="Empty"/>.</summary>
    public static SensitiveValueSet FromJson(string? json) =>
        json is null ? Empty : JsonSerializer.Deserialize<SensitiveValueSet>(json, JsonOptions) ?? Empty;

    /// <summary>Writes the set as JSON, or <c>null</c> when it has no value.</summary>
    public string? ToJson() => this == Empty ? null : JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Names the type only, so the values cannot reach a log through formatting.</summary>
    public override string ToString() => nameof(SensitiveValueSet);
}
