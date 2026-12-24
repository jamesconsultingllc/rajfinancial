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

    /// <summary>
    ///     The ID a not-found message names. Only a GUID is taken from the message, never its text.
    /// </summary>
    public static Guid? ResourceId(NotFoundException error) =>
        Guid.TryParse(GuidPattern().Match(error.Message).Value, out var id) ? id : null;

    private static string WithoutIndexes(string field)
    {
        var open = field.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
            return field;

        var close = field.LastIndexOf(']');
        return field[..open] + "[]" + (close > open ? field[(close + 1)..] : string.Empty);
    }

    [GeneratedRegex("[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();
}
