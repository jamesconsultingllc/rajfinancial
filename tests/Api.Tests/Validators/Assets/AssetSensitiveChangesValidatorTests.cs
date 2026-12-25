using AwesomeAssertions;
using FluentValidation.Results;
using RajFinancial.Api.Validators;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Validators.Assets;

/// <summary>
///     The rules for changing protected values. All identifiers are synthetic.
/// </summary>
public sealed class AssetSensitiveChangesValidatorTests
{
    private const string ACCOUNT_NUMBER = "TEST-0000-1234";
    private const string ROUTING_NUMBER = "123456780";
    private const string EIN = "00-0001234";
    private const string VIN = "TESTV1N0000123456";

    [Theory]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), ACCOUNT_NUMBER)]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "12")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "XX1234")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "#1234")]
    [InlineData(AssetType.Insurance, nameof(AssetSensitiveChanges.AccountNumber), "A.12-X")]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "TSTXXXTSTTS123456")]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), ROUTING_NUMBER)]
    [InlineData(AssetType.Business, nameof(AssetSensitiveChanges.Ein), EIN)]
    [InlineData(AssetType.Business, nameof(AssetSensitiveChanges.Ein), "000001234")]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), VIN)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "testv1n0000123456")]
    public void Valid_replacement_is_accepted(AssetType type, string field, string value)
    {
        var changes = Change(field, SensitiveFieldOperation.Replace, value);

        Create(type, changes).Should().BeEmpty();
        Update(type, changes).Should().BeEmpty();
    }

    [Theory]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "••••1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "****1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "•••••••••••123456", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "XXXX1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "xxxx1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "XXX1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "XX-XXX1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "####1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "##1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "\uFF0A\uFF0A\uFF0A\uFF0A1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "\uFF38\uFF38\uFF38\uFF381234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "...1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "\u20261234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), "X\u200BXXX1234", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "XXXXXXXXXXX123456", AssetErrorCodes.SensitiveValueMasked)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), " ", AssetErrorCodes.SensitiveValueRequired)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.AccountNumber), null, AssetErrorCodes.SensitiveValueRequired)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), "123456789", AssetErrorCodes.RoutingNumberInvalid)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), "12345678", AssetErrorCodes.RoutingNumberInvalid)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), "123456780\n", AssetErrorCodes.RoutingNumberInvalid)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.RoutingNumber), "١٢٣٤٥٦٧٨٠", AssetErrorCodes.RoutingNumberInvalid)]
    [InlineData(AssetType.Business, nameof(AssetSensitiveChanges.Ein), "0-00001234", AssetErrorCodes.EinInvalid)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "TESTVIN0000123456", AssetErrorCodes.VinInvalid)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.Vin), "TESTV1N", AssetErrorCodes.VinInvalid)]
    [InlineData(AssetType.Vehicle, nameof(AssetSensitiveChanges.RoutingNumber), ROUTING_NUMBER, AssetErrorCodes.SensitiveFieldNotApplicable)]
    [InlineData(AssetType.BankAccount, nameof(AssetSensitiveChanges.Ein), EIN, AssetErrorCodes.SensitiveFieldNotApplicable)]
    [InlineData(AssetType.Other, nameof(AssetSensitiveChanges.Vin), VIN, AssetErrorCodes.SensitiveFieldNotApplicable)]
    public void Invalid_replacement_is_rejected_without_repeating_the_value(
        AssetType type, string field, string? value, string code)
    {
        var changes = Change(field, SensitiveFieldOperation.Replace, value);

        var results = new[] { Create(type, changes), Update(type, changes) };
        foreach (var failure in results.Select(failures => failures.Should().ContainSingle().Subject))
        {
            failure.ErrorCode.Should().Be(code);
            failure.PropertyName.Should().StartWith($"{nameof(UpdateAssetRequest.Sensitive)}.{field}");
            if (!string.IsNullOrWhiteSpace(value))
                failure.ErrorMessage.Should().NotContain(value);
        }
    }

    [Fact]
    public void Account_number_over_100_characters_is_rejected() =>
        Create(AssetType.BankAccount, Change(nameof(AssetSensitiveChanges.AccountNumber), SensitiveFieldOperation.Replace, new string('1', 101)))
            .Should().ContainSingle().Which.ErrorCode.Should().Be(AssetErrorCodes.AccountNumberMaxLength);

    [Theory]
    [InlineData(SensitiveFieldOperation.Keep)]
    [InlineData(SensitiveFieldOperation.Clear)]
    public void Keep_and_clear_are_for_updates_only(SensitiveFieldOperation op)
    {
        var changes = Change(nameof(AssetSensitiveChanges.Vin), op, null);

        Update(AssetType.Vehicle, changes).Should().BeEmpty();
        Create(AssetType.Vehicle, changes).Should().ContainSingle()
            .Which.ErrorCode.Should().Be(AssetErrorCodes.SensitiveOperationInvalid);
    }

    [Theory]
    [InlineData(SensitiveFieldOperation.Keep)]
    [InlineData(SensitiveFieldOperation.Clear)]
    public void Value_with_keep_or_clear_is_rejected(SensitiveFieldOperation op) =>
        Update(AssetType.BankAccount, Change(nameof(AssetSensitiveChanges.AccountNumber), op, ACCOUNT_NUMBER))
            .Should().ContainSingle().Which.ErrorCode.Should().Be(AssetErrorCodes.SensitiveValueUnexpected);

    [Fact]
    public void Undefined_operation_is_rejected() =>
        Update(AssetType.BankAccount, Change(nameof(AssetSensitiveChanges.AccountNumber), (SensitiveFieldOperation)99, null))
            .Should().ContainSingle().Which.ErrorCode.Should().Be(AssetErrorCodes.SensitiveOperationInvalid);

    [Fact]
    public void Value_left_from_an_earlier_type_can_be_cleared() =>
        Update(AssetType.Other, Change(nameof(AssetSensitiveChanges.Vin), SensitiveFieldOperation.Clear, null))
            .Should().BeEmpty();

    private static List<ValidationFailure> Create(AssetType type, AssetSensitiveChanges changes) =>
        new CreateAssetRequestValidator().Validate(
            new CreateAssetRequest { Name = "Sample", Type = type, CurrentValue = 1, Sensitive = changes }).Errors;

    private static List<ValidationFailure> Update(AssetType type, AssetSensitiveChanges changes) =>
        new UpdateAssetRequestValidator().Validate(
            new UpdateAssetRequest { Name = "Sample", Type = type, CurrentValue = 1, Sensitive = changes }).Errors;

    private static AssetSensitiveChanges Change(string field, SensitiveFieldOperation op, string? value)
    {
        var change = new SensitiveFieldChange { Op = op, Value = value };
        return field switch
        {
            nameof(AssetSensitiveChanges.AccountNumber) => new AssetSensitiveChanges { AccountNumber = change },
            nameof(AssetSensitiveChanges.RoutingNumber) => new AssetSensitiveChanges { RoutingNumber = change },
            nameof(AssetSensitiveChanges.Ein) => new AssetSensitiveChanges { Ein = change },
            nameof(AssetSensitiveChanges.Vin) => new AssetSensitiveChanges { Vin = change },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }
}
