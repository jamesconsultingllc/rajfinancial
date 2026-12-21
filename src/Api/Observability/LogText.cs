using System.Globalization;
using System.Text;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Makes free text, such as an exception message, safe to log as one bounded log line.
/// </summary>
/// <remarks>
///     Exception messages can carry URL-decoded request values. Without this, a CR or LF in one
///     could forge a log entry in a plain-text sink (CWE-117), and a long one could flood the
///     logs. Control characters and the Unicode line and paragraph separators are escaped
///     (<c>\r</c>, <c>\n</c>, <c>\t</c>, otherwise <c>\uXXXX</c>), and the result is cut at
///     <see cref="MaxLength" /> characters. This applies to message arguments only: the
///     exception object passed to the logger is recorded by the sink as it is.
/// </remarks>
internal static class LogText
{
    /// <summary>The most characters of sanitized text that are kept.</summary>
    public const int MaxLength = 256;

    /// <summary>Appended when the text was cut at <see cref="MaxLength" />.</summary>
    public const string TruncationMarker = "...(truncated)";

    private const char LINE_SEPARATOR = '\u2028';
    private const char PARAGRAPH_SEPARATOR = '\u2029';

    /// <summary>
    ///     Returns <paramref name="text" /> with control and line-break characters escaped, cut
    ///     at <see cref="MaxLength" /> characters; an empty string for null.
    /// </summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var builder = new StringBuilder(Math.Min(text.Length, MaxLength + 1));
        foreach (var c in text)
        {
            AppendEscaped(builder, c);
            if (builder.Length > MaxLength)
            {
                builder.Length = MaxLength;
                return builder.Append(TruncationMarker).ToString();
            }
        }

        return builder.ToString();
    }

    private static void AppendEscaped(StringBuilder builder, char c)
    {
        switch (c)
        {
            case '\r':
                builder.Append("\\r");
                break;
            case '\n':
                builder.Append("\\n");
                break;
            case '\t':
                builder.Append("\\t");
                break;
            default:
                if (char.IsControl(c) || c is LINE_SEPARATOR or PARAGRAPH_SEPARATOR)
                    builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                else
                    builder.Append(c);
                break;
        }
    }
}
