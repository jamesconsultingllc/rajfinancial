using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The version of an asset as clients see it: the SQL row version in hexadecimal. Clients treat it
///     as opaque; the same text is the <c>version</c> field and the quoted <c>ETag</c>.
/// </summary>
internal static class AssetVersion
{
    private const int ROW_VERSION_BYTES = 8;

    public static string Format(byte[] rowVersion) => Convert.ToHexStringLower(rowVersion);

    public static string ToEntityTag(string version) => $"\"{version}\"";

    /// <summary>
    ///     Reads an <c>If-Match</c> value. Only one strong entity tag in the exact form the API returns
    ///     is accepted: <c>*</c>, weak tags and lists would not name the version a change is based on.
    /// </summary>
    public static bool TryParseEntityTag(string value, [NotNullWhen(true)] out string? version)
    {
        version = null;
        if (!EntityTagHeaderValue.TryParse(value, out var tag) || tag.IsWeak)
            return false;

        var text = tag.Tag.Trim('"');
        if (text.Length != ROW_VERSION_BYTES * 2 || !text.All(char.IsAsciiHexDigitLower))
            return false;

        version = text;
        return true;
    }
}
