using AwesomeAssertions;
using RajFinancial.Api.Tests.Contracts;
using RajFinancial.Api.Validators;
using RajFinancial.Api.Validators.Assets;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Tests.Validators;

public sealed class DisposeAssetRequestValidatorTests
{
    private static readonly DateTime Date = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);

    private static DisposeAssetRequest Valid => new() { DisposalDate = Date, DisposalPrice = 100, DisposalNotes = "Sample" };

    [Fact]
    public void Price_and_notes_are_optional()
    {
        ShouldAccept(Valid);
        ShouldAccept(new DisposeAssetRequest { DisposalDate = Date });
        ShouldAccept(Valid with { DisposalPrice = 0, DisposalNotes = new string('x', 2000) });
        ShouldAccept(Valid with { DisposalPrice = MetadataRules.MaxAmount });
    }

    [Fact]
    public void Date_is_required() =>
        ShouldReject(new DisposeAssetRequest(), nameof(DisposeAssetRequest.DisposalDate), AssetErrorCodes.DisposalDateRequired);

    [Fact]
    public void Date_that_is_already_tomorrow_elsewhere_is_accepted() =>
        ShouldAccept(Valid with { DisposalDate = DateTime.UtcNow.AddHours(14) });

    [Fact]
    public void Date_in_the_future_is_rejected() =>
        ShouldReject(
            Valid with { DisposalDate = DateTime.UtcNow.AddDays(2) },
            nameof(DisposeAssetRequest.DisposalDate), AssetErrorCodes.DisposalDateInFuture);

    [Fact]
    public void Date_that_cannot_be_stored_is_rejected()
    {
        foreach (var date in new[] { UnstorableDates.AfterMaxValue, DateTime.MinValue })
        {
            ShouldReject(
                Valid with { DisposalDate = date }, nameof(DisposeAssetRequest.DisposalDate), AssetErrorCodes.DateOutOfRange);
        }
    }

    [Theory]
    [InlineData(-0.01, AssetErrorCodes.DisposalPriceNegative)]
    [InlineData(double.NaN, AssetErrorCodes.DisposalPriceNegative)]
    [InlineData(1e16, AssetErrorCodes.AmountOutOfRange)]
    [InlineData(double.PositiveInfinity, AssetErrorCodes.AmountOutOfRange)]
    public void Price_that_is_negative_or_does_not_fit_is_rejected(double price, string code) =>
        ShouldReject(Valid with { DisposalPrice = price }, nameof(DisposeAssetRequest.DisposalPrice), code);

    [Fact]
    public void Notes_that_are_too_long_are_rejected() =>
        ShouldReject(
            Valid with { DisposalNotes = new string('x', 2001) },
            nameof(DisposeAssetRequest.DisposalNotes), AssetErrorCodes.DisposalNotesMaxLength);

    private static void ShouldAccept(DisposeAssetRequest request) =>
        new DisposeAssetRequestValidator().Validate(request).Errors.Should().BeEmpty();

    private static void ShouldReject(DisposeAssetRequest request, string field, string code) =>
        new DisposeAssetRequestValidator().Validate(request).Errors
            .Should().Contain(e => e.PropertyName == field && e.ErrorCode == code)
            .And.OnlyContain(e => e.PropertyName == field);
}
