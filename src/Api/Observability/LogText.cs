using System.Globalization;
using System.Text;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Makes free text, such as an exception message, safe to log as one bounded log line.
/// </summary>
/// <remarks>
///     Exception messages can carry URL-decoded request values. Without this, a CR or LF in one
///     could forge a log entry in a plain-text sink (CWE-117), a bidirectional override or a
///     zero-width character could make a log line read differently from what it holds, and a long
///     one could flood the logs. So the result:
///     <list type="bullet">
///         <item>escapes <c>\r</c>, <c>\n</c> and <c>\t</c> as such, and <c>\</c> as <c>\\</c>,
///         so an escape in the output can always be told from the same characters in the input;</item>
///         <item>escapes as <c>\uXXXX</c> every other control character, every format character
///         (<see cref="UnicodeCategory.Format" />: the bidirectional embeddings, overrides and
///         isolates U+202A–U+202E and U+2066–U+2069, the zero-width characters U+200B–U+200F, the
///         byte-order mark U+FEFF), the line and paragraph separators U+2028 and U+2029, and a lone
///         surrogate;</item>
///         <item>is cut at <see cref="MaxLength" /> characters, never inside an escape or a
///         surrogate pair, and marked with <see cref="TruncationMarker" />.</item>
///     </list>
///     This applies to message arguments only: the exception object passed to the logger is
///     recorded by the sink as it is.
/// </remarks>
internal static class LogText
{
    /// <summary>The most characters of sanitized text that are kept, before the marker.</summary>
    public const int MaxLength = 256;

    /// <summary>Appended when the text was cut at <see cref="MaxLength" />.</summary>
    public const string TruncationMarker = "...(truncated)";

    private const char LINE_SEPARATOR = '\u2028';
    private const char PARAGRAPH_SEPARATOR = '\u2029';

    /// <summary>The longest output for one input unit: <c>\uXXXX</c>.</summary>
    private const int MAX_ESCAPE_LENGTH = 6;

    /// <summary>
    ///     Returns <paramref name="text" /> with control, format, line-break and lone surrogate
    ///     characters and backslashes escaped, cut at <see cref="MaxLength" /> characters; an empty
    ///     string for null.
    /// </summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var builder = new StringBuilder(Math.Min(text.Length, MaxLength) + TruncationMarker.Length);
        Span<char> unit = stackalloc char[MAX_ESCAPE_LENGTH];
        var index = 0;
        while (index < text.Length)
        {
            var written = Escape(text, ref index, unit);
            if (builder.Length + written > MaxLength)
                return builder.Append(TruncationMarker).ToString();

            builder.Append(unit[..written]);
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Writes the output for the unit at <paramref name="index" /> (one character, or one
    ///     surrogate pair) to <paramref name="unit" /> and moves <paramref name="index" /> past it.
    /// </summary>
    /// <returns>How many characters were written.</returns>
    private static int Escape(string text, ref int index, Span<char> unit)
    {
        var c = text[index++];
        switch (c)
        {
            case '\\':
                return Write(unit, '\\', '\\');
            case '\r':
                return Write(unit, '\\', 'r');
            case '\n':
                return Write(unit, '\\', 'n');
            case '\t':
                return Write(unit, '\\', 't');
        }

        if (char.IsHighSurrogate(c) && index < text.Length && char.IsLowSurrogate(text[index]))
            return Write(unit, c, text[index++]);

        if (char.IsControl(c)
            || char.IsSurrogate(c)
            || c is LINE_SEPARATOR or PARAGRAPH_SEPARATOR
            || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
        {
            unit[0] = '\\';
            unit[1] = 'u';
            ((int)c).TryFormat(unit[2..], out _, "X4", CultureInfo.InvariantCulture);
            return MAX_ESCAPE_LENGTH;
        }

        unit[0] = c;
        return 1;
    }

    private static int Write(Span<char> unit, char first, char second)
    {
        unit[0] = first;
        unit[1] = second;
        return 2;
    }
}
