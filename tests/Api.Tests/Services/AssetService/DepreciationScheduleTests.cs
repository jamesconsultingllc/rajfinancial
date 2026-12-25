using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Hand-checked figures of <see cref="DepreciationCalculator.Schedule"/> and of the values it
///     shares with the asset detail.
/// </summary>
public class DepreciationScheduleTests
{
    [Fact]
    public void StraightLine_is_booked_per_month_from_the_month_placed_in_service()
    {
        var rows = DepreciationCalculator.Schedule(Asset(10_000, 1_000, 60, Utc(2024, 3, 15)));

        rows.Select(r => (r.Year, r.Months, r.Depreciation, r.ClosingBookValue)).Should().Equal(
            (2024, 10, 1_500m, 8_500m),
            (2025, 12, 1_800m, 6_700m),
            (2026, 12, 1_800m, 4_900m),
            (2027, 12, 1_800m, 3_100m),
            (2028, 12, 1_800m, 1_300m),
            (2029, 2, 300m, 1_000m));
        rows[0].OpeningBookValue.Should().Be(10_000m);
        rows[^1].AccumulatedDepreciation.Should().Be(9_000m);
    }

    [Fact]
    public void Rounded_years_add_up_to_exactly_the_depreciable_amount()
    {
        var rows = DepreciationCalculator.Schedule(Asset(1_000, 0, 36, Utc(2025, 1, 1)));

        rows.Select(r => r.Depreciation).Should().Equal(333.33m, 333.34m, 333.33m);
        rows.Sum(r => r.Depreciation).Should().Be(1_000m);
        rows[^1].ClosingBookValue.Should().Be(0m);
    }

    // Half of 100.01 is exactly between two cents.
    [Fact]
    public void Half_a_cent_is_rounded_away_from_zero()
    {
        var rows = DepreciationCalculator.Schedule(Asset(100.01m, 0, 2, Utc(2024, 12, 1)));

        rows.Select(r => r.Depreciation).Should().Equal(50.01m, 50.00m);
    }

    [Fact]
    public void DecliningBalance_changes_to_straight_line_and_ends_at_the_salvage_value()
    {
        // Rate 2/4 a month: 600, 300, then 150 and 150 of the 300 left over two months.
        var rows = DepreciationCalculator.Schedule(
            Asset(1_200, 0, 4, Utc(2024, 11, 1), DepreciationMethod.DecliningBalance));

        rows.Select(r => (r.Year, r.Depreciation, r.ClosingBookValue)).Should().Equal(
            (2024, 900m, 300m),
            (2025, 300m, 0m));
    }

    [Fact]
    public void DecliningBalance_stops_at_the_salvage_value()
    {
        var rows = DepreciationCalculator.Schedule(
            Asset(1_000, 400, 4, Utc(2024, 11, 1), DepreciationMethod.DecliningBalance));

        rows.Select(r => (r.Depreciation, r.ClosingBookValue)).Should().Equal((600m, 400m), (0m, 400m));
    }

    [Theory]
    [InlineData(DepreciationMethod.StraightLine)]
    [InlineData(DepreciationMethod.DecliningBalance)]
    public void The_last_year_of_a_long_odd_life_ends_exactly_at_the_salvage_value(DepreciationMethod method)
    {
        var rows = DepreciationCalculator.Schedule(Asset(98_765.43m, 1_234.56m, 77, Utc(2025, 8, 31), method));

        rows[^1].ClosingBookValue.Should().Be(1_234.56m);
        rows.Sum(r => r.Depreciation).Should().Be(98_765.43m - 1_234.56m);
        rows.Should().OnlyContain(r => r.Depreciation >= 0 && r.ClosingBookValue >= 1_234.56m);
        rows.Sum(r => r.Months).Should().Be(77);
    }

    [Fact]
    public void A_leap_day_in_service_counts_as_its_month()
    {
        var asset = Asset(1_200, 0, 12, Utc(2024, 2, 29));

        DepreciationCalculator.Schedule(asset).Select(r => (r.Year, r.Months, r.Depreciation))
            .Should().Equal((2024, 11, 1_100m), (2025, 1, 100m));
        DepreciationCalculator.Calculate(asset, Utc(2024, 2, 29))!.AccumulatedDepreciation.Should().Be(0m);
        DepreciationCalculator.Calculate(asset, Utc(2024, 3, 1))!.AccumulatedDepreciation.Should().Be(100m);
        DepreciationCalculator.Calculate(asset, Utc(2025, 2, 28))!.BookValue.Should().Be(0m);
    }

    [Fact]
    public void Months_are_counted_in_utc()
    {
        var asset = Asset(1_200, 0, 12, new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.FromHours(5)));

        DepreciationCalculator.Schedule(asset)[0].Year.Should().Be(2023);
    }

    [Fact]
    public void A_purchase_in_the_future_has_a_schedule_and_nothing_booked_yet()
    {
        var asset = Asset(1_200, 0, 12, Utc(2031, 1, 1));

        DepreciationCalculator.Schedule(asset).Should().ContainSingle(r => r.Year == 2031);
        DepreciationCalculator.Calculate(asset, Utc(2026, 1, 1))!.BookValue.Should().Be(1_200m);
    }

    [Fact]
    public void Nothing_is_booked_from_the_month_of_disposal()
    {
        var asset = Asset(10_000, 1_000, 60, Utc(2024, 3, 15));
        asset.IsDisposed = true;
        asset.DisposalDate = Utc(2025, 7, 10);

        DepreciationCalculator.Schedule(asset).Select(r => (r.Year, r.Months, r.ClosingBookValue))
            .Should().Equal((2024, 10, 8_500m), (2025, 6, 7_600m));
        var today = DepreciationCalculator.Calculate(asset, Utc(2027, 1, 1))!;
        today.BookValue.Should().Be(7_600m);
        today.MonthlyDepreciation.Should().Be(0m);
    }

    [Fact]
    public void An_asset_disposed_before_it_was_in_service_has_no_years()
    {
        var asset = Asset(10_000, 1_000, 60, Utc(2025, 3, 1));
        asset.IsDisposed = true;
        asset.DisposalDate = Utc(2024, 1, 1);

        DepreciationCalculator.Schedule(asset).Should().BeEmpty();
    }

    [Fact]
    public void The_longest_life_from_the_latest_date_stays_bounded()
    {
        var rows = DepreciationCalculator.Schedule(
            Asset(1_000_000_000_000_000m, 0, DepreciationCalculator.MaxUsefulLifeMonths, Utc(9998, 12, 31),
                DepreciationMethod.DecliningBalance));

        rows.Should().HaveCount(101);
        rows[^1].ClosingBookValue.Should().Be(0m);
    }

    [Fact]
    public void An_asset_disposed_in_the_month_it_was_placed_in_service_has_no_years()
    {
        var asset = Disposed(Asset(10_000, 1_000, 60, Utc(2024, 3, 15)), Utc(2024, 3, 20));

        DepreciationCalculator.Schedule(asset).Should().BeEmpty();
        var today = DepreciationCalculator.Calculate(asset, Utc(2026, 1, 1))!;
        today.AccumulatedDepreciation.Should().Be(0m);
        today.MonthlyDepreciation.Should().Be(0m);
    }

    [Fact]
    public void A_disposal_in_the_last_month_of_the_life_leaves_that_month_unbooked()
    {
        var asset = Disposed(Asset(10_000, 1_000, 60, Utc(2024, 3, 15)), Utc(2029, 2, 10));

        var last = DepreciationCalculator.Schedule(asset)[^1];

        (last.Year, last.Months, last.AccumulatedDepreciation, last.ClosingBookValue)
            .Should().Be((2029, 1, 8_850m, 1_150m));
    }

    public static TheoryData<DepreciationMethod, int?, int?, int?, DepreciationUnavailable> Unavailable => new()
    {
        { DepreciationMethod.None, 1000, 0, 12, DepreciationUnavailable.NotDepreciable },
        { DepreciationMethod.Macrs, 1000, 0, 12, DepreciationUnavailable.MethodUnsupported },
        { DepreciationMethod.StraightLine, null, 0, 12, DepreciationUnavailable.PurchasePriceMissing },
        { DepreciationMethod.StraightLine, 0, 0, 12, DepreciationUnavailable.PurchasePriceMissing },
        { DepreciationMethod.StraightLine, 1000, 0, null, DepreciationUnavailable.UsefulLifeMissing },
        { DepreciationMethod.StraightLine, 1000, 0, 0, DepreciationUnavailable.UsefulLifeMissing },
        { DepreciationMethod.StraightLine, 1000, 0, 1201, DepreciationUnavailable.UsefulLifeTooLong },
        { DepreciationMethod.StraightLine, 1000, 1000, 12, DepreciationUnavailable.SalvageNotBelowCost },
        { DepreciationMethod.StraightLine, 1000, 1500, 12, DepreciationUnavailable.SalvageNotBelowCost },
    };

    [Theory]
    [MemberData(nameof(Unavailable))]
    public void What_cannot_be_calculated_says_why_and_has_no_values(
        DepreciationMethod method, int? cost, int? salvage, int? life, DepreciationUnavailable why)
    {
        var asset = Asset(cost, salvage, life, Utc(2025, 1, 1), method);

        DepreciationCalculator.Check(asset).Should().Be(why);
        DepreciationCalculator.Calculate(asset, Utc(2026, 1, 1)).Should().BeNull();
    }

    [Fact]
    public void Without_any_date_nothing_can_be_calculated()
    {
        DepreciationCalculator.Check(Asset(1_000, 0, 12, null))
            .Should().Be(DepreciationUnavailable.InServiceDateMissing);
    }

    [Fact]
    public void The_schedule_contract_survives_both_formats()
    {
        var dto = Asset(10_000, 1_000, 60, Utc(2024, 3, 15)).ToDepreciationScheduleDto();

        dto.DisposalDate.Should().BeNull();
        AssertSurvivesBothFormats(dto);
    }

    [Theory]
    [InlineData(2025, 2)]
    [InlineData(0, 0)]
    public void A_disposed_schedule_survives_both_formats_with_and_without_years(int lastYear, int years)
    {
        // Disposed during the second year, or before anything was booked.
        var disposal = lastYear == 0 ? Utc(2024, 3, 20) : Utc(lastYear, 7, 10);
        var dto = Disposed(Asset(10_000, 1_000, 60, Utc(2024, 3, 15)), disposal).ToDepreciationScheduleDto();

        dto.DisposalDate.Should().Be(disposal.UtcDateTime);
        dto.Years.Should().HaveCount(years);
        AssertSurvivesBothFormats(dto);
    }

    private static void AssertSurvivesBothFormats(DepreciationScheduleDto dto)
    {
        MemoryPackSerializer.Deserialize<DepreciationScheduleDto>(MemoryPackSerializer.Serialize(dto))
            .Should().BeEquivalentTo(dto);
        JsonSerializer.Deserialize<DepreciationScheduleDto>(JsonSerializer.Serialize(dto))
            .Should().BeEquivalentTo(dto);
    }

    private static DepreciableAsset Disposed(DepreciableAsset asset, DateTimeOffset on)
    {
        asset.IsDisposed = true;
        asset.DisposalDate = on;
        return asset;
    }

    private static DateTimeOffset Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);

    private static DepreciableAsset Asset(
        decimal? cost,
        decimal? salvage,
        int? life,
        DateTimeOffset? inService,
        DepreciationMethod method = DepreciationMethod.StraightLine) => new()
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        Name = "Sample",
        Type = AssetType.Vehicle,
        PurchasePrice = cost,
        SalvageValue = salvage,
        UsefulLifeMonths = life,
        InServiceDate = inService,
        DepreciationMethod = method
    };
}
