using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Reads and writes the metadata column of an asset: the metadata record as JSON, with the same
///     <c>type</c> discriminator as the API.
/// </summary>
internal static class AssetMetadataJson
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SkipUnknownMembers } }
    };

    /// <summary>Writes metadata as JSON, or <c>null</c> when there is none.</summary>
    public static string? Serialize(IAssetMetadata? metadata) =>
        metadata is null ? null : JsonSerializer.Serialize(metadata, JsonOptions);

    /// <summary>
    ///     Reads metadata from the column. Text that cannot be read gives <c>null</c>, so one row never
    ///     prevents the others from being returned; the service logs the asset.
    /// </summary>
    public static IAssetMetadata? Deserialize(string? json)
    {
        if (json is null)
            return null;

        try
        {
            return JsonSerializer.Deserialize<IAssetMetadata>(json, JsonOptions);
        }
        catch (System.Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    // Requests reject unknown members. Stored rows must stay readable after a field is retired.
    private static void SkipUnknownMembers(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind == JsonTypeInfoKind.Object)
            typeInfo.UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip;
    }
}
