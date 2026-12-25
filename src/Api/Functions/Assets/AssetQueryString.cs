using System.Globalization;
using Microsoft.Azure.Functions.Worker.Http;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Functions.Assets;

/// <summary>
///     Reads the query string of the asset endpoints. A name or value it does not know is refused, never
///     ignored, and never repeated in the message.
/// </summary>
internal static class AssetQueryString
{
    private const string OWNER_USER_ID = "ownerUserId";
    private const string TYPE = "type";
    private const string DISPOSED = "disposed";
    private const string SORT = "sort";
    private const string LIMIT = "limit";
    private const string CURSOR = "cursor";

    private const char TYPE_SEPARATOR = ',';

    private static readonly (string Value, AssetSortBy By, bool Descending)[] Sorts =
    [
        ("name", AssetSortBy.Name, false),
        ("-name", AssetSortBy.Name, true),
        ("value", AssetSortBy.CurrentValue, false),
        ("-value", AssetSortBy.CurrentValue, true),
        ("purchaseDate", AssetSortBy.PurchaseDate, false),
        ("-purchaseDate", AssetSortBy.PurchaseDate, true)
    ];

    /// <summary>Reads the query string of <c>GET /api/assets</c>.</summary>
    /// <exception cref="ValidationException">A name or value is not supported.</exception>
    public static (Guid? OwnerUserId, AssetListQuery Query) ReadList(HttpRequestData request)
    {
        var values = ReadValues(request, OWNER_USER_ID, TYPE, DISPOSED, SORT, LIMIT, CURSOR);
        var (sortBy, descending) = ReadSort(values);
        return (ReadOwnerUserId(values), new AssetListQuery
        {
            Types = ReadTypes(values),
            Disposed = ReadDisposed(values),
            SortBy = sortBy,
            Descending = descending,
            Limit = ReadLimit(values),
            Cursor = values.GetValueOrDefault(CURSOR)
        });
    }

    /// <summary>Reads the query string of <c>GET /api/assets/summary</c>.</summary>
    /// <exception cref="ValidationException">A name or value is not supported.</exception>
    public static Guid? ReadSummary(HttpRequestData request) =>
        ReadOwnerUserId(ReadValues(request, OWNER_USER_ID));

    private static Dictionary<string, string> ReadValues(HttpRequestData request, params string[] allowed)
    {
        var values = new Dictionary<string, string>();
        foreach (var key in request.Query.AllKeys)
        {
            var name = Array.Find(allowed, a => a.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (name is null)
            {
                throw Refuse(
                    AssetErrorCodes.QueryParameterUnknown, "query", $"Supported query parameters: {string.Join(", ", allowed)}.");
            }

            if (request.Query.GetValues(key) is not [{ Length: > 0 } value])
                throw RefuseValue(name, "one value that is not empty");

            values.Add(name, value);
        }

        return values;
    }

    private static Guid? ReadOwnerUserId(Dictionary<string, string> values)
    {
        if (!values.TryGetValue(OWNER_USER_ID, out var value))
            return null;

        return Guid.TryParse(value, out var id) ? id : throw RefuseValue(OWNER_USER_ID, "a GUID");
    }

    private static AssetTypeFilter ReadTypes(Dictionary<string, string> values)
    {
        if (!values.TryGetValue(TYPE, out var value))
            return AssetTypeFilter.All;

        // No more values than there are types, which also bounds the work done on them.
        var all = Enum.GetValues<AssetType>();
        var parts = value.Split(TYPE_SEPARATOR, all.Length + 1);
        if (parts.Length > all.Length)
            throw RefuseTypes();

        return AssetTypeFilter.Of(parts.Select(part => ReadType(all, part)).ToArray());
    }

    // Enum.TryParse would also accept spaces and signs.
    private static AssetType ReadType(AssetType[] all, string value) =>
        all.Where(type => value.Equals(type.ToString(), StringComparison.OrdinalIgnoreCase)
                          || value == ((int)type).ToString(CultureInfo.InvariantCulture))
            .Select(type => (AssetType?)type)
            .FirstOrDefault()
        ?? throw RefuseTypes();

    private static ValidationException RefuseTypes() =>
        RefuseValue(TYPE, "the names or numbers of asset types, separated by commas");

    private static AssetDisposedFilter ReadDisposed(Dictionary<string, string> values) =>
        values.GetValueOrDefault(DISPOSED) switch
        {
            null or "false" => AssetDisposedFilter.Active,
            "true" => AssetDisposedFilter.Disposed,
            "all" => AssetDisposedFilter.All,
            _ => throw RefuseValue(DISPOSED, "all, true or false")
        };

    private static (AssetSortBy By, bool Descending) ReadSort(Dictionary<string, string> values)
    {
        if (!values.TryGetValue(SORT, out var value))
            return (AssetSortBy.Name, false);

        foreach (var sort in Sorts)
        {
            if (sort.Value == value)
                return (sort.By, sort.Descending);
        }

        throw RefuseValue(SORT, $"one of {string.Join(", ", Sorts.Select(s => s.Value))}");
    }

    private static int ReadLimit(Dictionary<string, string> values)
    {
        if (!values.TryGetValue(LIMIT, out var value))
            return AssetListQuery.DEFAULT_LIMIT;

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
               && limit is >= 1 and <= AssetListQuery.MAX_LIMIT
            ? limit
            : throw RefuseValue(LIMIT, $"a whole number from 1 to {AssetListQuery.MAX_LIMIT}");
    }

    private static ValidationException RefuseValue(string name, string expected) =>
        Refuse(AssetErrorCodes.QueryValueInvalid, name, $"The query parameter {name} must be {expected}.");

    private static ValidationException Refuse(string code, string field, string message) =>
        new(message, new Dictionary<string, object> { [field] = new List<string> { message } }) { ErrorCode = code };
}
