using System.Text.Json;
using System.Text.Json.Nodes;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Builds the JSON schema <c>AiConfirmFunction</c> publishes to the model:
/// the wrapped inner tool's schema, patched to require the two security
/// arguments (<see cref="AiConfirmArgumentNames.ConfirmationToken"/> and
/// <see cref="AiConfirmArgumentNames.PayloadHash"/>).
/// </summary>
/// <remarks>
/// Extracted from <c>AiConfirmFunction</c> to keep the decorator's type
/// fan-out under Sonar S1200. Pure function — no DI, no state.
/// </remarks>
internal static class ConfirmToolSchemaAugmenter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Clones <paramref name="innerSchema"/> and overlays
    /// <c>confirmation_token</c> + <c>payload_hash</c> string properties
    /// marked required. The returned <see cref="JsonElement"/> is independent
    /// of the source document.
    /// </summary>
    internal static JsonElement Augment(JsonElement innerSchema)
    {
        var node = JsonNode.Parse(innerSchema.GetRawText()) as JsonObject
            ?? new JsonObject { ["type"] = "object" };

        if (node["type"] is null)
        {
            node["type"] = "object";
        }

        if (node["properties"] is not JsonObject properties)
        {
            properties = [];
            node["properties"] = properties;
        }
        properties[AiConfirmArgumentNames.ConfirmationToken] = new JsonObject
        {
            ["type"] = "string",
            ["description"] = "Raw confirmation token returned by the partner write-preview tool's preview envelope. Echo verbatim.",
        };
        properties[AiConfirmArgumentNames.PayloadHash] = new JsonObject
        {
            ["type"] = "string",
            ["description"] = "Hex-encoded SHA-256 of the canonicalized preview payload, echoed from the preview envelope's payloadHashSha256 field.",
        };

        if (node["required"] is not JsonArray required)
        {
            required = [];
            node["required"] = required;
        }
        AddIfMissing(required, AiConfirmArgumentNames.ConfirmationToken);
        AddIfMissing(required, AiConfirmArgumentNames.PayloadHash);

        return JsonSerializer.SerializeToElement(node, JsonOptions);
    }

    private static void AddIfMissing(JsonArray array, string value)
    {
        foreach (var item in array)
        {
            if (item is JsonValue v && v.TryGetValue<string>(out var s) && string.Equals(s, value, StringComparison.Ordinal))
            {
                return;
            }
        }
        array.Add(value);
    }
}
