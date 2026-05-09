using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Pure deterministic JSON canonicalization for preview payloads
/// (B2 AC4 — AB#657). Implements an RFC 8785-style scheme:
/// <list type="bullet">
///   <item>Object members are emitted with keys sorted by UTF-16 code-unit ordinal value (Ordinal compare).</item>
///   <item>Arrays preserve insertion order.</item>
///   <item>Strings are emitted with the minimal JSON escape set (RFC 8259 §7).</item>
///   <item>Numbers are emitted in their original textual form (System.Text.Json's <see cref="JsonElement.GetRawText"/> after a whitespace-stripping reparse) — callers are responsible for normalizing decimal precision before issuing the preview.</item>
///   <item>Whitespace, comments, and trailing commas are stripped.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// The canonical byte sequence is the input to <see cref="Sha256Hex"/>, which
/// produces the <c>PayloadHashSha256</c> persisted on every
/// <see cref="ConfirmationTokenEntry"/>. WritePreview issuance and Confirm
/// verification MUST use this single utility — divergent canonicalization
/// would cause every confirm to fail as <c>HashMismatch</c> (anti-enum
/// surfaces as <c>AI_WRITE_REQUIRES_PREVIEW</c>).
/// </para>
/// <para>
/// Architecture invariant: only <c>ConfirmationTokenIssuer</c> and
/// <c>AiConfirmFunction</c> may invoke <see cref="Sha256Hex"/>.
/// </para>
/// </remarks>
internal static class PreviewPayloadCanonicalizer
{
    /// <summary>
    /// Returns the canonical UTF-8 byte sequence for <paramref name="payload"/>.
    /// </summary>
    public static byte[] Canonicalize(JsonElement payload)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = false,
            SkipValidation = false,
        }))
        {
            WriteCanonical(writer, payload);
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Returns the lowercase hex SHA-256 of the canonical bytes of <paramref name="payload"/>.
    /// </summary>
    public static string Sha256Hex(JsonElement payload)
    {
        var canonical = Canonicalize(payload);
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(canonical, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in EnumerateSortedProperties(element))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;

            case JsonValueKind.Number:
                // Preserve the lexical form the caller produced. Callers that need
                // decimal-precision normalization MUST do it before issuing the preview.
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: false);
                break;

            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;

            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;

            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;

            case JsonValueKind.Undefined:
                throw new InvalidOperationException(
                    "Cannot canonicalize a JsonElement with ValueKind=Undefined.");

            default:
                throw new InvalidOperationException(
                    $"Unsupported JsonValueKind '{element.ValueKind}' in preview canonicalization.");
        }
    }

    private static IEnumerable<JsonProperty> EnumerateSortedProperties(JsonElement objectElement)
    {
        var properties = new List<JsonProperty>();
        foreach (var property in objectElement.EnumerateObject())
        {
            properties.Add(property);
        }
        properties.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return properties;
    }
}
