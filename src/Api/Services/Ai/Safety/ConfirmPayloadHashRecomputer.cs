using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Server-side payload-binding helper for <see cref="AiConfirmFunction"/>.
/// Re-canonicalizes the model-presented arguments (excluding the two
/// security keys <see cref="AiConfirmArgumentNames.ConfirmationToken"/>
/// and <see cref="AiConfirmArgumentNames.PayloadHash"/>) using
/// <see cref="PreviewPayloadCanonicalizer"/> and exposes a constant-time
/// equality check for two SHA-256-hex strings.
/// </summary>
/// <remarks>
/// Extracted from <see cref="AiConfirmFunction"/> to keep its
/// type fan-out (S1200) under the 30-dependency cap. The contract is
/// documented on <c>AiPreview.PayloadHashSha256</c> ("the server NEVER
/// trusts the client-supplied hash; it re-canonicalizes the payload
/// presented at confirm time"); this is the single piece of code that
/// honors that contract for confirm-tool invocations.
/// </remarks>
internal static class ConfirmPayloadHashRecomputer
{
    /// <summary>SHA-256 lowercase-hex length (= 64 chars).</summary>
    public const int HashHexLength = 64;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Computes the canonical SHA-256 hex of <paramref name="arguments"/>
    /// after stripping the two security keys.
    /// </summary>
    public static string ComputeCanonicalHash(AIFunctionArguments arguments)
    {
        // Build a fresh dict containing only the model's domain args.
        // AIFunctionArguments.Services is exposed as a property, not a key,
        // so it is naturally excluded from this iteration.
        var domainArgs = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in arguments)
        {
            if (string.Equals(pair.Key, AiConfirmArgumentNames.ConfirmationToken, StringComparison.Ordinal) ||
                string.Equals(pair.Key, AiConfirmArgumentNames.PayloadHash, StringComparison.Ordinal))
            {
                continue;
            }
            domainArgs[pair.Key] = pair.Value;
        }

        // Round-trip via JsonSerializer + JsonDocument: produces a JsonElement
        // whose property order is the dict's insertion order (irrelevant —
        // PreviewPayloadCanonicalizer sorts keys ordinally before hashing).
        var json = JsonSerializer.SerializeToUtf8Bytes(domainArgs, JsonOptions);
        using var doc = JsonDocument.Parse(json);
        return PreviewPayloadCanonicalizer.Sha256Hex(doc.RootElement);
    }

    /// <summary>
    /// Constant-time comparison of two lowercase-hex SHA-256 strings.
    /// Both must be exactly 64 chars; on any other length returns false
    /// without crashing.
    /// </summary>
    public static bool FixedTimeHashEquals(string presented, string computed)
    {
        if (presented.Length != HashHexLength || computed.Length != HashHexLength)
        {
            return false;
        }
        // ASCII-safe: callers constrain inputs to [0-9a-f].
        Span<byte> presentedBytes = stackalloc byte[HashHexLength];
        Span<byte> computedBytes = stackalloc byte[HashHexLength];
        Encoding.ASCII.GetBytes(presented, presentedBytes);
        Encoding.ASCII.GetBytes(computed, computedBytes);
        return CryptographicOperations.FixedTimeEquals(presentedBytes, computedBytes);
    }
}
