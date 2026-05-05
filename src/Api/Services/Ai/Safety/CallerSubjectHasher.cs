using System.Security.Cryptography;
using System.Text;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Stateless helper that derives a stable opaque hash from a caller's subject claim,
/// suitable for use as a confirmation-token partition key, log correlation key, or
/// other identity-derived storage key without exposing the raw OID.
/// </summary>
/// <remarks>
/// Uses SHA-256 over UTF-8 bytes of the input, base64url-encoded. The output is
/// constant-length (43 chars), URL-safe, and one-way; it is NOT a secret and does
/// NOT replace authentication. The HMAC variant in
/// <c>DefaultAiTelemetryRedactor</c> is used for telemetry redaction with a secret
/// key; this helper is for non-secret identity correlation only.
/// </remarks>
internal static class CallerSubjectHasher
{
    public static string Hash(string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        Span<byte> hash = stackalloc byte[32];
        var bytes = Encoding.UTF8.GetBytes(subject);
        SHA256.HashData(bytes, hash);
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
    {
        var encoded = Convert.ToBase64String(bytes);
        return encoded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
