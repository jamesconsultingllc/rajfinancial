using AwesomeAssertions;
using FluentValidation.Results;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Tests.Contracts;
using RajFinancial.Api.Validators;
using RajFinancial.Api.Validators.Assets;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Validators.Assets;

/// <summary>Amounts and dates of the asset itself must fit their columns.</summary>
public sealed class AssetAmountAndDateTests
{
    private const decimal LARGEST_DECIMAL_18_2 = 9_999_999_999_999_999.99m;

    [Theory]
    [InlineData(1e300)]
    [InlineData(1e16)]
    [InlineData(double.PositiveInfinity)]
    public void Amount_that_does_not_fit_is_rejected(double amount) =>
        AssertRejected(amount, null, AssetErrorCodes.AmountOutOfRange,
            "CurrentValue", "PurchasePrice", "SalvageValue", "MarketValue");

    [Fact]
    public void Largest_accepted_amount_fits_the_column()
    {
        AssertRejected(MetadataRules.MaxAmount, null, AssetErrorCodes.AmountOutOfRange);
        MetadataRules.MaxAmount.ToMoney().Should().BeLessThanOrEqualTo(LARGEST_DECIMAL_18_2);
    }

    [Fact]
    public void Date_that_cannot_be_stored_is_rejected() =>
        AssertRejected(1, UnstorableDates.AfterMaxValue, AssetErrorCodes.DateOutOfRange,
            "PurchaseDate", "InServiceDate", "LastValuationDate");

    private static void AssertRejected(double amount, DateTime? date, string code, params string[] fields)
    {
        List<ValidationFailure>[] results =
        [
            new CreateAssetRequestValidator().Validate(new CreateAssetRequest
            {
                Name = "Sample", Type = AssetType.Other, CurrentValue = amount, PurchasePrice = amount, SalvageValue = amount,
                MarketValue = amount, PurchaseDate = date, InServiceDate = date, LastValuationDate = date
            }).Errors,
            new UpdateAssetRequestValidator().Validate(new UpdateAssetRequest
            {
                Name = "Sample", Type = AssetType.Other, CurrentValue = amount, PurchasePrice = amount, SalvageValue = amount,
                MarketValue = amount, PurchaseDate = date, InServiceDate = date, LastValuationDate = date
            }).Errors
        ];

        foreach (var failures in results)
        {
            failures.Select(f => f.PropertyName).Should().BeEquivalentTo(fields);
            failures.Should().OnlyContain(f => f.ErrorCode == code);
        }
    }
}
