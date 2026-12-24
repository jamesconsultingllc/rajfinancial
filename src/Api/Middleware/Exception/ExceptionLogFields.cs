using System.Text.Json;
using System.Text.RegularExpressions;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
///     The details of an exception that are safe to put in a log entry (AB#1320).
/// </summary>
internal static partial class ExceptionLogFields
{
    /// <summary>
    ///     Which fields failed, without their values. An indexer can be a key the caller chose, so
    ///     everything between the first "[" and the last "]" is left out; the property after it stays.
    /// </summary>
    public static string FieldNames(ValidationException error) => error.Errors is null
        ? string.Empty
        : LogText.Sanitize(string.Join(",", error.Errors.Keys.Select(WithoutIndexes)));

    /// <summary>For an unreadable body: the line the parser stopped at, counted from zero.</summary>
    public static long? LineNumber(ValidationException error) =>
        (error.InnerException as JsonException)?.LineNumber;

    /// <summary>For an unreadable body: the byte in that line the parser stopped at, counted from zero.</summary>
    public static long? BytePosition(ValidationException error) =>
        (error.InnerException as JsonException)?.BytePositionInLine;

    /// <summary>
    ///     The IDs a not-found message names: at most two, as in "role X was not found on entity Y".
    ///     Only GUIDs are taken from the message, never its text.
    /// </summary>
    public static string? ResourceIds(NotFoundException error)
    {
        var ids = GuidPattern().Matches(error.Message).Take(2).Select(match => Guid.Parse(match.Value).ToString());
        var joined = string.Join(",", ids);
        return joined.Length > 0 ? joined : null;
    }

    private static string WithoutIndexes(string field)
    {
        // A caller-chosen key can itself hold brackets, so indexers cannot be paired reliably.
        // Cutting from the first "[" to the last "]" turns Items[0].Children[1].Name into Items[].Name.
        var open = field.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
            return field;

        var close = field.LastIndexOf(']');
        return field[..open] + "[]" + (close > open ? field[(close + 1)..] : string.Empty);
    }

    [GeneratedRegex("[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();
}
