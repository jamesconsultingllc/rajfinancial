using RajFinancial.Api.Services.Versioning;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The position after the last asset of a page. URLs are logged, so it names that asset by ID and
///     version instead of holding its name, value or date. The sort it belongs to is part of it.
/// </summary>
internal sealed record AssetCursor(AssetSortBy SortBy, bool Descending, Guid AssetId, string Version)
{
    private const byte FORMAT = 1;
    private const int ID_OFFSET = 2;
    private const int ID_BYTES = 16;
    private const int VERSION_OFFSET = ID_OFFSET + ID_BYTES;
    private const int VERSION_BYTES = 8;
    private const int TOTAL_BYTES = VERSION_OFFSET + VERSION_BYTES;
    private const int ENCODED_LENGTH = 35;

    // Twice the column, plus one when descending. The two name sorts are 0 and 1.
    private const int DIRECTIONS = 2;
    private const int SORT_CODES = DIRECTIONS * ((int)AssetSortBy.PurchaseDate + 1);

    public string Encode()
    {
        var bytes = new byte[TOTAL_BYTES];
        bytes[0] = FORMAT;
        bytes[1] = (byte)((int)SortBy * DIRECTIONS + Convert.ToByte(Descending));
        AssetId.TryWriteBytes(bytes.AsSpan(ID_OFFSET));
        Convert.FromHexString(Version).CopyTo(bytes, VERSION_OFFSET);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>Accepts only a text that <see cref="Encode"/> could have returned.</summary>
    public static bool TryDecode(string text, [NotNullWhen(true)] out AssetCursor? cursor)
    {
        cursor = null;
        if (text.Length != ENCODED_LENGTH || !Base64Url.IsValid(text))
            return false;

        var bytes = Base64Url.DecodeFromChars(text);
        if (bytes is not [FORMAT, < SORT_CODES, ..] || bytes.Length != TOTAL_BYTES)
            return false;

        var decoded = new AssetCursor(
            (AssetSortBy)(bytes[1] / DIRECTIONS),
            bytes[1] % DIRECTIONS == 1,
            new Guid(bytes.AsSpan(ID_OFFSET, ID_BYTES)),
            RecordVersion.Format(bytes[VERSION_OFFSET..]));
        if (decoded.Encode() != text)
            return false;

        cursor = decoded;
        return true;
    }
}
