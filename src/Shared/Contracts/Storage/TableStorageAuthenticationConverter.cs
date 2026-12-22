using System.ComponentModel;
using System.Globalization;

namespace RajFinancial.Shared.Contracts.Storage;

/// <summary>
/// Configuration binder converter for <see cref="TableStorageAuthentication"/> that never throws
/// for string input, so a mistyped (or pasted secret) value can never reach startup diagnostics
/// through the binder's conversion error, which repeats the configured text. Non-string input is
/// handled by <see cref="EnumConverter"/> unchanged.
/// </summary>
/// <remarks>
/// <para>
/// An absent setting keeps the <see cref="TableStorageAuthentication.ConnectionString"/> default
/// (an explicit <c>ConnectionString</c> is equally valid). An explicit value is first trimmed of surrounding white space as <see cref="string.Trim()"/> does
/// (spaces, tabs, carriage returns, line feeds and other Unicode white space). What remains must be
/// either a defined member name in any casing, or an optional leading <c>-</c> followed only by
/// ASCII digits that fits in an <see cref="int"/>. Such an integer binds by its value (leading
/// zeros are allowed, so <c>01</c> is 1 and <c>-0</c> is 0), and startup validation rejects any
/// undefined number.
/// </para>
/// <para>
/// Everything else converts to <see cref="Unrecognized"/>: blank or white-space-only text, a
/// leading <c>+</c>, hexadecimal, non-ASCII digits, integer overflow, comma-combined names, and
/// embedded white space or control characters (as well as non-white-space control characters such
/// as NUL at either end). Startup validation rejects it without echoing the configured text.
/// </para>
/// </remarks>
public sealed class TableStorageAuthenticationConverter : EnumConverter
{
    /// <summary>Undefined value produced for any text that is not a single defined mode.</summary>
    public const TableStorageAuthentication Unrecognized = (TableStorageAuthentication)int.MinValue;

    /// <summary>Creates the converter for <see cref="TableStorageAuthentication"/>.</summary>
    public TableStorageAuthenticationConverter()
        : base(typeof(TableStorageAuthentication))
    {
    }

    /// <inheritdoc />
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
    {
        if (value is not string text)
            return base.ConvertFrom(context, culture, value);

        var trimmed = text.Trim();
        var named = Enum.GetValues<TableStorageAuthentication>()
            .Where(mode => string.Equals(trimmed, mode.ToString(), StringComparison.OrdinalIgnoreCase))
            .Select(mode => (TableStorageAuthentication?)mode)
            .FirstOrDefault();
        if (named is { } namedMode)
            return namedMode;

        return IsAsciiInteger(trimmed)
               && int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? (TableStorageAuthentication)number
            : Unrecognized;
    }

    private static bool IsAsciiInteger(string text)
    {
        var digits = text.StartsWith('-') ? text.AsSpan(1) : text.AsSpan();
        return digits.Length > 0 && digits.IndexOfAnyExceptInRange('0', '9') < 0;
    }
}
