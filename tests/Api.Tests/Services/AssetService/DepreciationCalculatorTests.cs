using AwesomeAssertions;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Unit tests for <see cref="DepreciationCalculator"/>.
///     Covers all depreciation methods, edge cases, and guard conditions.
/// </summary>
public class DepreciationCalculatorTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // Zero / guard conditions
    // =========================================================================

    [Fact]
    public void Calculate_MethodNone_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.None);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_NullPurchasePrice_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine, purchasePrice: null);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_ZeroPurchasePrice_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine, purchasePrice: 0);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_NullUsefulLife_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine, usefulLifeMonths: null);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_ZeroUsefulLife_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine, usefulLifeMonths: 0);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_NullInServiceDateAndNullPurchaseDate_ReturnsNull()
    {
        var asset = new DepreciableAsset
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Test",
            Type = AssetType.Vehicle,
            CurrentValue = 10000,
            PurchasePrice = 10000,
            PurchaseDate = null,
            InServiceDate = null,
            DepreciationMethod = DepreciationMethod.StraightLine,
            SalvageValue = 1000,
            UsefulLifeMonths = 60
        };
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_SalvageValueExceedsPurchasePrice_ReturnsNull()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine, purchasePrice: 1000, salvageValue: 1500);
        var result = DepreciationCalculator.Calculate(asset, AsOf);
        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_AsOfBeforeInServiceDate_ReturnsZeroAccumulated()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine,
            inServiceDate: new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        result.AccumulatedDepreciation.Should().Be(0m);
        result.BookValue.Should().Be(10000m);
        result.DepreciationPercentComplete.Should().Be(0m);
    }

    [Fact]
    public void Calculate_FallsBackToPurchaseDateWhenInServiceDateNull()
    {
        var purchaseDate = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var asset = CreateAsset(DepreciationMethod.StraightLine,
            inServiceDate: null, purchaseDate: purchaseDate);

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        // 12 months elapsed, should have some depreciation
        result.AccumulatedDepreciation.Should().BeGreaterThan(0);
    }

    // =========================================================================
    // Straight-line depreciation
    // =========================================================================

    [Fact]
    public void StraightLine_BasicCalculation_CorrectValues()
    {
        // $10,000 asset, $1,000 salvage, 60 months useful life, 12 months elapsed
        var asset = CreateAsset(DepreciationMethod.StraightLine,
            purchasePrice: 10000, salvageValue: 1000, usefulLifeMonths: 60,
            inServiceDate: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        // Monthly: (10000 - 1000) / 60 = 150
        result.MonthlyDepreciation.Should().Be(150m);
        // Accumulated: 150 * 12 = 1800
        result.AccumulatedDepreciation.Should().Be(1800m);
        // Book value: 10000 - 1800 = 8200
        result.BookValue.Should().Be(8200m);
        // Percent: 12/60 = 0.2
        result.DepreciationPercentComplete.Should().Be(0.2m);
    }

    [Fact]
    public void StraightLine_FullyDepreciated_CapsAtSalvageValue()
    {
        // 120 months elapsed on 60 month asset
        var asset = CreateAsset(DepreciationMethod.StraightLine,
            purchasePrice: 10000, salvageValue: 1000, usefulLifeMonths: 60,
            inServiceDate: new DateTimeOffset(2016, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        result.BookValue.Should().Be(1000m); // salvage value floor
        result.DepreciationPercentComplete.Should().Be(1.0m);
    }

    [Fact]
    public void StraightLine_NullSalvageValue_TreatsAsZero()
    {
        var asset = CreateAsset(DepreciationMethod.StraightLine,
            purchasePrice: 6000, salvageValue: null, usefulLifeMonths: 60,
            inServiceDate: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        // Monthly: 6000 / 60 = 100
        result.MonthlyDepreciation.Should().Be(100m);
    }

    // =========================================================================
    // Declining balance depreciation
    // =========================================================================

    [Fact]
    public void DecliningBalance_books_twice_the_straight_line_rate_in_the_first_month()
    {
        var asset = CreateAsset(DepreciationMethod.DecliningBalance,
            inServiceDate: new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        result.AccumulatedDepreciation.Should().Be(333.33m);
        result.BookValue.Should().Be(9_666.67m);
        result.MonthlyDepreciation.Should().Be(333.33m);
    }

    [Theory]
    [InlineData(2025, 1, 900, 300, 300)]
    [InlineData(2025, 2, 1_050, 150, 150)]
    [InlineData(2025, 3, 1_200, 0, 0)]
    public void DecliningBalance_reports_the_last_month_booked_until_fully_depreciated(
        int year, int month, int accumulated, int book, int monthly)
    {
        var asset = CreateAsset(DepreciationMethod.DecliningBalance, purchasePrice: 1_200, salvageValue: 0,
            usefulLifeMonths: 4, inServiceDate: new DateTimeOffset(2024, 11, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(
            asset, new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero))!;

        result.AccumulatedDepreciation.Should().Be(accumulated);
        result.BookValue.Should().Be(book);
        result.MonthlyDepreciation.Should().Be(monthly);
    }

    // 1,000 x 2/6 = 333.333..., then 222.222...: the running totals are 333.33 and 555.56.
    [Fact]
    public void DecliningBalance_reports_the_monthly_amount_that_the_running_total_moved_by()
    {
        var asset = CreateAsset(DepreciationMethod.DecliningBalance, purchasePrice: 1_000, salvageValue: 0,
            usefulLifeMonths: 6, inServiceDate: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var first = DepreciationCalculator.Calculate(asset, new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero))!;
        var second = DepreciationCalculator.Calculate(asset, new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero))!;

        first.AccumulatedDepreciation.Should().Be(333.33m);
        second.AccumulatedDepreciation.Should().Be(555.56m);
        second.MonthlyDepreciation.Should().Be(222.23m);
    }

    // The salvage value is reached in the second of four months.
    [Fact]
    public void DecliningBalance_reports_no_amount_once_the_salvage_value_is_reached()
    {
        var asset = CreateAsset(DepreciationMethod.DecliningBalance, purchasePrice: 1_000, salvageValue: 400,
            usefulLifeMonths: 4, inServiceDate: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero))!;

        result.BookValue.Should().Be(400m);
        result.MonthlyDepreciation.Should().Be(0m);
    }

    [Theory]
    [InlineData(DepreciationMethod.StraightLine)]
    [InlineData(DepreciationMethod.DecliningBalance)]
    public void A_fully_depreciated_asset_has_no_monthly_amount(DepreciationMethod method)
    {
        var asset = CreateAsset(method, inServiceDate: new DateTimeOffset(2016, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        result.BookValue.Should().Be(1_000m);
        result.MonthlyDepreciation.Should().Be(0m);
    }

    [Theory]
    [InlineData(DepreciationMethod.StraightLine, 150)]
    [InlineData(DepreciationMethod.DecliningBalance, 0)]
    public void Before_a_month_is_booked_only_straight_line_has_a_monthly_amount(
        DepreciationMethod method, int monthly)
    {
        var asset = CreateAsset(method, inServiceDate: AsOf);

        var result = DepreciationCalculator.Calculate(asset, AsOf)!;

        result.AccumulatedDepreciation.Should().Be(0m);
        result.MonthlyDepreciation.Should().Be(monthly);
    }

    // =========================================================================
    // MACRS depreciation
    // =========================================================================

    [Fact]
    public void Macrs_is_not_calculated_without_the_tax_tables()
    {
        var result = DepreciationCalculator.Calculate(CreateAsset(DepreciationMethod.Macrs), AsOf);

        result.Should().BeNull();
    }

    // =========================================================================
    // Helper
    // =========================================================================

    private static DepreciableAsset CreateAsset(
        DepreciationMethod method,
        decimal? purchasePrice = 10000,
        decimal? salvageValue = 1000,
        int? usefulLifeMonths = 60,
        DateTimeOffset? inServiceDate = null,
        DateTimeOffset? purchaseDate = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        Name = "Test Asset",
        Type = AssetType.Vehicle,
        CurrentValue = purchasePrice ?? 0,
        PurchasePrice = purchasePrice,
        PurchaseDate = purchaseDate ?? inServiceDate,
        InServiceDate = inServiceDate ?? new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
        DepreciationMethod = method,
        SalvageValue = salvageValue,
        UsefulLifeMonths = usefulLifeMonths,
        CreatedAt = DateTimeOffset.UtcNow
    };
}
