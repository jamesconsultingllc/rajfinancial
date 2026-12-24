using FluentAssertions;
using RajFinancial.Api.Validators.Assets;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;

namespace RajFinancial.Api.Tests.Validators.Assets;

/// <summary>Custom fields that look like a protected value are refused. Every identifier is synthetic.</summary>
public class CustomFieldValidatorTests
{
    private readonly CustomFieldValidator sut = new();

    [Theory]
    [InlineData("Account", "sensitive.accountNumber")]
    [InlineData("Account #", "sensitive.accountNumber")]
    [InlineData("account number 2", "sensitive.accountNumber")]
    [InlineData("My bank_account-no", "sensitive.accountNumber")]
    [InlineData("mybankaccount", "sensitive.accountNumber")]
    [InlineData("Acct.", "sensitive.accountNumber")]
    [InlineData("acctNo", "sensitive.accountNumber")]
    [InlineData("POLICY ID", "sensitive.accountNumber")]
    [InlineData("IBAN", "sensitive.accountNumber")]
    [InlineData("Routing", "sensitive.routingNumber")]
    [InlineData("ABA number", "sensitive.routingNumber")]
    [InlineData("Bank account routing no", "sensitive.routingNumber")]
    [InlineData("Company EIN", "sensitive.ein")]
    [InlineData("companyEIN", "sensitive.ein")]
    [InlineData("Tax ID", "sensitive.ein")]
    [InlineData("taxId", "sensitive.ein")]
    [InlineData("tax_id_number", "sensitive.ein")]
    [InlineData("vinNumber", "sensitive.vin")]
    [InlineData("VINs", "sensitive.vin")]
    [InlineData("V.I.N. of the car", "sensitive.vin")]
    [InlineData("vin2", "sensitive.vin")]
    [InlineData("\uFF36\uFF29\uFF2E", "sensitive.vin")]
    [InlineData("v\u200Bin", "sensitive.vin")]
    [InlineData("SSN", "Social Security")]
    [InlineData("Social security number", "Social Security")]
    public void A_name_of_a_protected_value_is_refused(string key, string advice)
    {
        var failure = sut.Validate(new CustomField { Key = key, Value = "TQ7" }).Errors.Should().ContainSingle().Subject;

        failure.PropertyName.Should().Be(nameof(CustomField.Key));
        failure.ErrorCode.Should().Be(AssetErrorCodes.MetadataSensitiveValue);
        failure.ErrorMessage.Should().Contain(advice).And.NotContain("TQ7");
    }

    [Theory]
    [InlineData("Vintage")]
    [InlineData("Protein")]
    [InlineData("Discount")]
    [InlineData("Cabana")]
    [InlineData("Accountant")]
    [InlineData("Accounting software")]
    [InlineData("Vinyl color")]
    [InlineData("Provincial stamp")]
    [InlineData("Being repaired")]
    [InlineData("Taxi driver")]
    [InlineData("Taxidermist")]
    [InlineData("Shelf")]
    [InlineData("\u68DA")]
    [InlineData("Bad \uD800 text")]
    public void An_ordinary_name_is_accepted(string key) =>
        sut.Validate(new CustomField { Key = key, Value = "B4" }).IsValid.Should().BeTrue();

    [Theory]
    [InlineData("123456780", "sensitive.routingNumber")]
    [InlineData(" 123456780 ", "sensitive.routingNumber")]
    [InlineData("00-0001234", "sensitive.ein")]
    [InlineData("TESTV1N0000123456", "sensitive.vin")]
    [InlineData("testv1n0000123456", "sensitive.vin")]
    public void A_protected_value_under_another_name_is_refused(string value, string advice)
    {
        var failure = sut.Validate(new CustomField { Key = "Shelf", Value = value }).Errors.Should().ContainSingle().Subject;

        failure.PropertyName.Should().Be(nameof(CustomField.Value));
        failure.ErrorCode.Should().Be(AssetErrorCodes.MetadataSensitiveValue);
        failure.ErrorMessage.Should().Contain(advice).And.NotContain(value.Trim());
    }

    [Theory]
    [InlineData("123456789")] // Nine digits without a valid checksum.
    [InlineData("500000005")] // A valid checksum, but no routing number starts with 50.
    [InlineData("12345678")]
    [InlineData("1,250.75")]
    [InlineData("2025-03-14")]
    [InlineData("555-0100")]
    [InlineData("12345678901234567")]
    [InlineData("ABCDEFGHJKLMNPRST")]
    [InlineData("Bought in 2019")]
    [InlineData("Bad \uD800 text")]
    public void An_ordinary_value_is_accepted(string value) =>
        sut.Validate(new CustomField { Key = "Shelf", Value = value }).IsValid.Should().BeTrue();
}
