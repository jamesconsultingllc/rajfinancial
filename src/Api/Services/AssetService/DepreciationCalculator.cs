// ============================================================================
// RAJ Financial - Depreciation Calculator
// ============================================================================
// Pure/static computation of depreciation values. All methods are stateless
// and require no DI. Used by AssetService to populate computed fields on
// AssetDetailDto at read time.
// ============================================================================

using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Computes depreciation values for depreciable assets.
/// </summary>
/// <remarks>
///     <para>
///         All methods are static and pure — no database access, no side effects. The values on the
///         asset detail and the yearly schedule come from the same month-by-month figures.
///     </para>
///     <para>
///         Depreciation is booked per calendar month (UTC), starting with the month the asset is
///         placed in service. A month counts once the next one has begun, so nothing is booked for
///         the month of disposal.
///     </para>
/// </remarks>
public static class DepreciationCalculator
{
    /// <summary>The longest useful life that is calculated, which bounds the schedule to 101 years.</summary>
    public const int MaxUsefulLifeMonths = 1200;

    private const int MONTHS_PER_YEAR = 12;

    /// <summary>Why nothing can be calculated for the asset, or <c>null</c> when it can.</summary>
    public static DepreciationUnavailable? Check(DepreciableAsset asset) => asset switch
    {
        { DepreciationMethod: DepreciationMethod.None } => DepreciationUnavailable.NotDepreciable,
        // MACRS needs the tax tables, which the specification does not give.
        { DepreciationMethod: not (DepreciationMethod.StraightLine or DepreciationMethod.DecliningBalance) } =>
            DepreciationUnavailable.MethodUnsupported,
        { PurchasePrice: null or <= 0 } => DepreciationUnavailable.PurchasePriceMissing,
        { UsefulLifeMonths: null or <= 0 } => DepreciationUnavailable.UsefulLifeMissing,
        { UsefulLifeMonths: > MaxUsefulLifeMonths } => DepreciationUnavailable.UsefulLifeTooLong,
        { InServiceDate: null, PurchaseDate: null } => DepreciationUnavailable.InServiceDateMissing,
        _ when (asset.SalvageValue ?? 0m) >= asset.PurchasePrice => DepreciationUnavailable.SalvageNotBelowCost,
        _ => null
    };

    /// <summary>
    ///     The depreciation of the asset as of a date, or <c>null</c> when <see cref="Check"/> says why not.
    /// </summary>
    /// <param name="asset">The depreciable asset entity.</param>
    /// <param name="asOf">The date to compute depreciation as of. Defaults to <see cref="DateTimeOffset.UtcNow"/>.</param>
    public static DepreciationResult? Calculate(DepreciableAsset asset, DateTimeOffset? asOf = null)
    {
        if (Check(asset) is not null)
            return null;

        var now = asOf ?? DateTimeOffset.UtcNow;
        var disposed = asset is { IsDisposed: true, DisposalDate: not null } && asset.DisposalDate <= now;
        var life = asset.UsefulLifeMonths!.Value;
        var booked = BookedMonths(asset, disposed ? asset.DisposalDate!.Value : now);

        decimal accumulated = 0m, previous = 0m;
        foreach (var total in AccumulatedByMonth(asset).Take(booked))
        {
            previous = accumulated;
            accumulated = total;
        }

        var depreciable = asset.PurchasePrice!.Value - (asset.SalvageValue ?? 0m);
        var finished = disposed || accumulated.ToCents() >= depreciable.ToCents();

        // Straight-line has one rate; a declining balance has the amount by which the last month booked
        // moved the rounded total, so that it adds up with the accumulated values shown.
        var monthly = asset.DepreciationMethod == DepreciationMethod.StraightLine
            ? depreciable / life
            : accumulated.ToCents() - previous.ToCents();

        return new DepreciationResult
        {
            AccumulatedDepreciation = accumulated.ToCents(),
            BookValue = asset.PurchasePrice!.Value - accumulated.ToCents(),
            MonthlyDepreciation = finished ? 0m : monthly.ToCents(),
            DepreciationPercentComplete = (decimal)booked / life
        };
    }

    /// <summary>
    ///     One row for each calendar year in which months are booked, up to the end of the useful
    ///     life or the disposal. Call it only when <see cref="Check"/> returns <c>null</c>.
    /// </summary>
    public static IReadOnlyList<DepreciationYear> Schedule(DepreciableAsset asset)
    {
        if (Check(asset) is { } why)
            throw new InvalidOperationException($"No schedule can be calculated: {why}.");

        var cost = asset.PurchasePrice!.Value;
        var first = MonthIndex(InService(asset));
        var booked = asset is { IsDisposed: true, DisposalDate: { } disposal }
            ? BookedMonths(asset, disposal)
            : asset.UsefulLifeMonths!.Value;

        var rows = new List<DepreciationYear>();
        var before = 0m;
        foreach (var year in AccumulatedByMonth(asset)
                     .Take(booked)
                     .Select((total, month) => (Year: (first + month) / MONTHS_PER_YEAR, Total: total))
                     .GroupBy(m => m.Year))
        {
            // Rounding the running total, not each year, makes the years add up to the total.
            var after = year.Last().Total.ToCents();
            rows.Add(new DepreciationYear(year.Key, year.Count(), cost - before, after - before, after, cost - after));
            before = after;
        }

        return rows;
    }

    /// <summary>The depreciation accumulated after each month of the useful life, not rounded.</summary>
    private static IEnumerable<decimal> AccumulatedByMonth(DepreciableAsset asset)
    {
        var cost = asset.PurchasePrice!.Value;
        var salvage = asset.SalvageValue ?? 0m;
        var life = asset.UsefulLifeMonths!.Value;
        var book = cost;

        for (var month = 1; month <= life; month++)
        {
            if (asset.DepreciationMethod == DepreciationMethod.StraightLine)
            {
                yield return (cost - salvage) * month / life;
                continue;
            }

            // Double declining balance, changing to straight-line over the months left once that
            // is more, so the last month ends at the salvage value.
            var amount = Math.Max(book * 2 / life, (book - salvage) / (life - month + 1));
            book -= Math.Min(amount, book - salvage);
            yield return cost - book;
        }
    }

    private static int BookedMonths(DepreciableAsset asset, DateTimeOffset until) =>
        Math.Clamp(MonthIndex(until) - MonthIndex(InService(asset)), 0, asset.UsefulLifeMonths!.Value);

    private static DateTimeOffset InService(DepreciableAsset asset) =>
        (asset.InServiceDate ?? asset.PurchaseDate)!.Value;

    private static int MonthIndex(DateTimeOffset date) =>
        date.UtcDateTime.Year * MONTHS_PER_YEAR + date.UtcDateTime.Month - 1;
}

/// <summary>Why the depreciation of an asset cannot be calculated.</summary>
public enum DepreciationUnavailable
{
    NotDepreciable,
    MethodUnsupported,
    PurchasePriceMissing,
    UsefulLifeMissing,
    UsefulLifeTooLong,
    InServiceDateMissing,
    SalvageNotBelowCost
}

/// <summary>One calendar year of a depreciation schedule, in cents.</summary>
public sealed record DepreciationYear(
    int Year,
    int Months,
    decimal OpeningBookValue,
    decimal Depreciation,
    decimal AccumulatedDepreciation,
    decimal ClosingBookValue);

/// <summary>
///     Result of a depreciation calculation for a single asset.
/// </summary>
public sealed record DepreciationResult
{
    /// <summary>Total depreciation accumulated from in-service date to the calculation date.</summary>
    public required decimal AccumulatedDepreciation { get; init; }

    /// <summary>Current book value: PurchasePrice - AccumulatedDepreciation.</summary>
    public required decimal BookValue { get; init; }

    /// <summary>Depreciation expense per month under the current method.</summary>
    public required decimal MonthlyDepreciation { get; init; }

    /// <summary>Percentage of useful life elapsed (0.0 to 1.0).</summary>
    public required decimal DepreciationPercentComplete { get; init; }
}
