using System.Text.Json.Serialization;
using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets.Metadata;

/// <summary>
///     Metadata for vehicle assets (cars, trucks, motorcycles, etc.).
///     The VIN is a protected value: see <see cref="AssetSensitiveChanges.Vin"/>.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed partial record VehicleMetadata : IAssetMetadata
{
    /// <summary>Vehicle manufacturer (e.g. Tesla, Ford, BMW).</summary>
    [MemoryPackOrder(0)]
    public required string Make { get; init; }

    /// <summary>Vehicle model (e.g. Model 3, F-150, X5).</summary>
    [MemoryPackOrder(1)]
    public required string Model { get; init; }

    /// <summary>Model year (4-digit).</summary>
    [MemoryPackOrder(2)]
    public required int Year { get; init; }

    /// <summary>Current odometer reading.</summary>
    [MemoryPackOrder(3)]
    public int? Mileage { get; init; }

    /// <summary>Exterior color.</summary>
    [MemoryPackOrder(4)]
    public string? Color { get; init; }

    /// <summary>License plate number.</summary>
    [MemoryPackOrder(5)]
    public string? LicensePlate { get; init; }
}
