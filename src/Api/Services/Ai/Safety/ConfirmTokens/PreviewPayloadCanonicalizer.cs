using System.Buffers;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Pure deterministic JSON canonicalization for preview payloads
/// (B2 AC4 — AB#657). Implements an RFC 8785-style scheme:
/// <list type="bullet">
///   <item>Object members are emitted with keys sorted by UTF-16 code-unit ordinal value (Ordinal compare).</item>
///   <item>Arrays preserve insertion order.</item>
///   <item>Strings are emitted with the minimal RFC 8259 §7 escape set (control characters U+0000–U+001F, <c>"</c>, and <c>\</c>) — non-ASCII characters are written literally as UTF-8 bytes, not <c>\uXXXX</c>-escaped. This matches the contract of <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/>, which is supplied explicitly to <see cref="Utf8JsonWriter"/> below so the canonical byte sequence does not depend on the runtime default encoder (<see cref="JavaScriptEncoder.Default"/> escapes additional characters and would change hashes across .NET releases or globalization settings).</item>
///   <item>Numbers are emitted in their original textual form via <see cref="JsonElement.GetRawText"/> — callers are responsible for normalizing decimal precision before issuing the preview.</item>
///   <item>Insignificant whitespace between tokens does not survive into a <see cref="JsonElement"/>, so it is implicitly absent from the canonical output. Comments and trailing commas are not observable here either: <see cref="JsonDocument.Parse(string, JsonDocumentOptions)"/> rejects them by default before a <see cref="JsonElement"/> ever exists, so this canonicalizer never sees them.</item>
///   <item>Duplicate property names within the same object are rejected (<see cref="InvalidOperationException"/>) to preserve the byte-for-byte determinism guarantee — <c>List&lt;T&gt;.Sort</c> is unstable, and RFC 8785 §3.2.3 likewise requires unique keys.</item>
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
#pragma warning disable S125 // Explanatory narrative comment; not commented-out code.
            // Use UnsafeRelaxedJsonEscaping so the canonical byte sequence is
            // the minimal RFC 8259 §7 escape set advertised in the type's
            // remarks (only U+0000–U+001F, " and \). The default encoder
            // (JavaScriptEncoder.Default) escapes a much larger set including
            // <, >, &, ', + and most non-ASCII — which would change the hash
            // depending on payload content and could change across runtime
            // versions. "Unsafe" here refers to HTML/JS injection contexts;
            // we are computing a hash of bytes, not embedding in HTML.
#pragma warning restore S125
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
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

        // Reject duplicate keys: List<T>.Sort is not stable, so two properties
        // with identical names would have an unspecified relative order across
        // runtime versions, breaking the byte-for-byte determinism guarantee
        // (and producing different SHA-256 hashes for the same logical input).
        // RFC 8785 §3.2.3 (JCS) likewise treats duplicate names as an error.
        for (var i = 1; i < properties.Count; i++)
        {
            if (string.Equals(properties[i].Name, properties[i - 1].Name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Duplicate property name '{properties[i].Name}' in preview payload object — canonicalization requires unique keys.");
            }
        }

        return properties;
    }
}
