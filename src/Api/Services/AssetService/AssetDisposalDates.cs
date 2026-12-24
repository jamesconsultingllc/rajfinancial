using RajFinancial.Api.Middleware;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Keeps the disposal of an asset from being dated before its purchase, whichever of the two dates
///     a request changes. Only the calendar dates (UTC) count, because the times carry no meaning.
/// </summary>
internal static class AssetDisposalDates
{
    private const string DISPOSAL_MESSAGE = "Disposal date must not be before the purchase date";
    private const string PURCHASE_MESSAGE = "Purchase date must not be after the disposal date";

    /// <exception cref="ValidationException">The new disposal date is before the purchase date.</exception>
    public static void CheckDisposalDate(DateTimeOffset disposal, DateTimeOffset? purchase)
    {
        if (IsBefore(disposal, purchase))
            throw NewException(nameof(DisposeAssetRequest.DisposalDate), DISPOSAL_MESSAGE);
    }

    /// <exception cref="ValidationException">The new purchase date is after the disposal date.</exception>
    public static void CheckPurchaseDate(DateTimeOffset? purchase, DateTimeOffset? disposal)
    {
        if (IsBefore(disposal, purchase))
            throw NewException(nameof(UpdateAssetRequest.PurchaseDate), PURCHASE_MESSAGE);
    }

    private static bool IsBefore(DateTimeOffset? disposal, DateTimeOffset? purchase) =>
        disposal?.UtcDateTime.Date < purchase?.UtcDateTime.Date;

    private static ValidationException NewException(string field, string message) =>
        new(message, new Dictionary<string, object> { [field] = new List<string> { message } })
        {
            ErrorCode = AssetErrorCodes.DisposalBeforePurchase
        };
}
