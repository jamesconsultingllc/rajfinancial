using System.Reflection;
using System.Text.Json.Serialization;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Tells which <see cref="AssetType"/> a metadata record belongs to. Read from the JSON
///     discriminators on <see cref="IAssetMetadata"/>, so there is one mapping to maintain.
/// </summary>
internal static class AssetMetadataTypes
{
    private static readonly IReadOnlyDictionary<Type, AssetType> Map = typeof(IAssetMetadata)
        .GetCustomAttributes<JsonDerivedTypeAttribute>()
        .ToDictionary(
            attribute => attribute.DerivedType,
            attribute => Enum.Parse<AssetType>((string)attribute.TypeDiscriminator!));

    /// <summary>Whether <paramref name="metadata"/> is the metadata record of <paramref name="type"/>.</summary>
    public static bool Matches(IAssetMetadata metadata, AssetType type) =>
        Map.TryGetValue(metadata.GetType(), out var expected) && expected == type;
}
