namespace RajFinancial.Api.Services.Ai.Tools.Assets;

// Everything the asset tools return, and so everything about an asset that can reach the model
// provider: an opaque reference, type, value, dates and counts. No name, description, address,
// note, institution, identifier (not even masked) or custom field. These are an allow-list, not
// a filtered DTO; a unit test pins their properties.

internal sealed record AssetAiList(int Total, int Page, int PageCount, IReadOnlyList<AssetAiListItem> Assets);

internal sealed record AssetAiListItem(
    string Reference,
    string Type,
    decimal Value,
    string? PurchaseDate,
    string? LastValuationDate,
    string CreatedDate,
    string? UpdatedDate);

internal sealed record AssetAiSummary(int Count, decimal TotalValue, IReadOnlyList<AssetAiTypeTotal> Types);

internal sealed record AssetAiTypeTotal(string Type, int Count, decimal Value);
