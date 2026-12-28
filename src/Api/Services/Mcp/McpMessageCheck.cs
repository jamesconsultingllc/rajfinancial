using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>
///     Whether a message can be read, decided before the SDK sees it, so that a failure inside the SDK
///     is not mistaken for a bad message.
/// </summary>
internal static class McpMessageCheck
{
    private const string UTF8_CHARSET = "utf-8";

    public static bool IsReadable(HttpRequest request, byte[] body)
    {
        var charset = MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            ? HeaderUtilities.RemoveQuotes(type.Charset)
            : default;
        return (!charset.HasValue || charset.Equals(UTF8_CHARSET, StringComparison.OrdinalIgnoreCase))
               && Utf8.IsValid(body)
               && IsReadableJson(body);
    }

    private static bool IsReadableJson(byte[] body)
    {
        try
        {
            using var message = JsonDocument.Parse(body, new JsonDocumentOptions { AllowDuplicateProperties = false });
            DecodeText(message.RootElement);
            return HasReadableParameters(message.RootElement);
        }
        // Not JSON, a repeated member, more than 64 levels, or an escape that is no character.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    // Parsing leaves escapes as they are; reading a string is what rejects a broken one.
    private static void DecodeText(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    DecodeText(item);
                }

                break;
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    _ = member.Name;
                    DecodeText(member.Value);
                }

                break;
        }
    }

    // MCP parameters are an object, and these members of it are read as strings.
    private static bool HasReadableParameters(JsonElement message)
    {
        if (!message.TryGetProperty("params", out var parameters) || parameters.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        return parameters.ValueKind == JsonValueKind.Object
               && IsStringOrAbsent(parameters, "name")
               && IsStringOrAbsent(parameters, "uri")
               && IsStringOrAbsent(parameters, "protocolVersion")
               && (!parameters.TryGetProperty("_meta", out var meta)
                   || (meta.ValueKind == JsonValueKind.Object
                       && IsStringOrAbsent(meta, "io.modelcontextprotocol/protocolVersion")));
    }

    private static bool IsStringOrAbsent(JsonElement element, string name) =>
        !element.TryGetProperty(name, out var member) || member.ValueKind == JsonValueKind.String;
}
