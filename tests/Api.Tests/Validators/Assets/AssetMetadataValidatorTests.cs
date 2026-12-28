using AwesomeAssertions;
using FluentValidation.Results;
using RajFinancial.Api.Tests.Contracts;
using RajFinancial.Api.Validators;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Validators.Assets;

/// <summary>
///     The per-type metadata rules, checked through the create and update validators.
/// </summary>
public sealed class AssetMetadataValidatorTests
{
    private const string MARKER = "MARKER";

    public static TheoryData<AssetType> Types => AssetTypeSamples.Types;

    [Theory]
    [MemberData(nameof(Types))]
    public void Complete_metadata_is_accepted(AssetType type) =>
        Validate(type, AssetTypeSamples.All[type]).Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Types))]
    public void Metadata_of_another_type_is_rejected(AssetType type)
    {
        var other = type == AssetType.Vehicle ? AssetType.Other : AssetType.Vehicle;

        Validate(type, AssetTypeSamples.All[other]).Should().ContainSingle()
            .Which.ErrorCode.Should().Be(AssetErrorCodes.MetadataTypeMismatch);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Metadata_may_be_left_out(AssetType type) => Validate(type, null).Should().BeEmpty();

    [Fact]
    public void Every_metadata_date_is_checked()
    {
        var checkedDates = new List<string>();
        foreach (var (type, sample) in AssetTypeSamples.Create())
        {
            foreach (var (path, owner, property) in Dates(sample, "Metadata"))
            {
                foreach (var date in new[] { UnstorableDates.AfterMaxValue, DateTime.MaxValue, DateTime.MinValue })
                {
                    var original = property.GetValue(owner);
                    property.SetValue(owner, date);
                    var failures = Validate(type, sample);
                    property.SetValue(owner, original);

                    failures.Should().ContainSingle(path).Which.PropertyName.Should().Be(path);
                    failures[0].ErrorCode.Should().Be(AssetErrorCodes.MetadataFieldOutOfRange);
                }

                checkedDates.Add(path);
            }
        }

        checkedDates.Should().Contain(["Metadata.VestingSchedule[0].Date", "Metadata.Registrations[0].FilingDate"])
            .And.HaveCountGreaterThanOrEqualTo(12);
    }

    /// <summary>All date properties of a sample, in nested records too. Every sample fills every list.</summary>
    private static IEnumerable<(string Path, object Owner, System.Reflection.PropertyInfo Property)> Dates(object owner, string path)
    {
        foreach (var property in owner.GetType().GetProperties())
        {
            if ((Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) == typeof(DateTime))
                yield return ($"{path}.{property.Name}", owner, property);

            if (property.GetValue(owner) is not Array { Length: > 0 } items || !items.GetValue(0)!.GetType().IsClass)
                continue;

            foreach (var nested in Dates(items.GetValue(0)!, $"{path}.{property.Name}[0]"))
                yield return nested;
        }
    }

    public static TheoryData<string, string> InvalidCases
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var (name, testCase) in Cases)
                data.Add(name, $"{testCase.Field}|{testCase.Code}");
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void Invalid_metadata_reports_the_field(string name, string expected)
    {
        var (type, metadata, _, _) = Cases[name];

        var failures = Validate(type, metadata);

        failures.Select(f => $"{f.PropertyName}|{f.ErrorCode}").Should().Contain(expected);
        failures.Should().OnlyContain(f => !f.ErrorMessage.Contains(MARKER), "messages never repeat submitted text");
    }

    private static readonly Dictionary<string, (AssetType Type, IAssetMetadata Metadata, string Field, string Code)> Cases = new()
    {
        ["vehicle without make"] = (AssetType.Vehicle, Sample<VehicleMetadata>() with { Make = " " },
            "Metadata.Make", AssetErrorCodes.MetadataFieldRequired),
        ["vehicle two-digit year"] = (AssetType.Vehicle, Sample<VehicleMetadata>() with { Year = 24 },
            "Metadata.Year", AssetErrorCodes.MetadataFieldOutOfRange),
        ["vehicle long plate"] = (AssetType.Vehicle, Sample<VehicleMetadata>() with { LicensePlate = MARKER + new string('A', 100) },
            "Metadata.LicensePlate", AssetErrorCodes.MetadataFieldMaxLength),
        ["real estate country"] = (AssetType.RealEstate, Sample<RealEstateMetadata>() with { Country = MARKER },
            "Metadata.Country", AssetErrorCodes.MetadataFieldInvalid),
        ["real estate null country"] = (AssetType.RealEstate, Sample<RealEstateMetadata>() with { Country = null! },
            "Metadata.Country", AssetErrorCodes.MetadataFieldRequired),
        ["real estate infinite lot"] = (AssetType.RealEstate, Sample<RealEstateMetadata>() with { LotSizeAcres = double.PositiveInfinity },
            "Metadata.LotSizeAcres", AssetErrorCodes.MetadataFieldOutOfRange),
        ["real estate NaN bathrooms"] = (AssetType.RealEstate, Sample<RealEstateMetadata>() with { Bathrooms = double.NaN },
            "Metadata.Bathrooms", AssetErrorCodes.MetadataFieldOutOfRange),
        ["investment null holding"] = (AssetType.Investment, Sample<InvestmentMetadata>() with { Holdings = [null!] },
            "Metadata.Holdings[0]", AssetErrorCodes.MetadataFieldRequired),
        ["investment holding ticker"] = (AssetType.Investment,
            Sample<InvestmentMetadata>() with { Holdings = [new Holding { Ticker = "", HoldingType = HoldingType.Etf, Shares = 1 }] },
            "Metadata.Holdings[0].Ticker", AssetErrorCodes.MetadataFieldRequired),
        ["investment RSU grant date"] = (AssetType.Investment, Sample<InvestmentMetadata>() with { GrantDate = null },
            "Metadata.GrantDate", AssetErrorCodes.MetadataFieldRequired),
        ["investment negative vesting"] = (AssetType.Investment,
            Sample<InvestmentMetadata>() with { VestingSchedule = [new VestingEvent { Date = DateTime.UnixEpoch, Shares = -1 }] },
            "Metadata.VestingSchedule[0].Shares", AssetErrorCodes.MetadataFieldOutOfRange),
        ["investment too many holdings"] = (AssetType.Investment,
            Sample<InvestmentMetadata>() with { Holdings = [.. Enumerable.Repeat(Sample<InvestmentMetadata>().Holdings![0], 1001)] },
            "Metadata.Holdings", AssetErrorCodes.MetadataTooManyItems),
        ["retirement vesting over 100"] = (AssetType.Retirement, Sample<RetirementMetadata>() with { VestingPercent = 101 },
            "Metadata.VestingPercent", AssetErrorCodes.MetadataFieldOutOfRange),
        ["retirement tier"] = (AssetType.Retirement,
            Sample<RetirementMetadata>() with { EmployerMatchTiers = [new EmployerMatchTier { MatchPercent = -1, OnFirst = 3 }] },
            "Metadata.EmployerMatchTiers[0].MatchPercent", AssetErrorCodes.MetadataFieldOutOfRange),
        ["bank unknown account type"] = (AssetType.BankAccount, Sample<BankAccountMetadata>() with { BankAccountType = (BankAccountType)999 },
            "Metadata.BankAccountType", AssetErrorCodes.MetadataFieldInvalid),
        ["bank negative term"] = (AssetType.BankAccount, Sample<BankAccountMetadata>() with { Term = -1 },
            "Metadata.Term", AssetErrorCodes.MetadataFieldOutOfRange),
        ["insurance unknown frequency"] = (AssetType.Insurance, Sample<InsuranceMetadata>() with { PremiumFrequency = (PremiumFrequency)999 },
            "Metadata.PremiumFrequency", AssetErrorCodes.MetadataFieldInvalid),
        ["insurance rider"] = (AssetType.Insurance,
            Sample<InsuranceMetadata>() with { Riders = [new PolicyRider { RiderType = PolicyRiderType.Other, Value = double.NaN }] },
            "Metadata.Riders[0].Value", AssetErrorCodes.MetadataFieldOutOfRange),
        ["business zero ownership"] = (AssetType.Business, Sample<BusinessMetadata>() with { OwnershipPercent = 0 },
            "Metadata.OwnershipPercent", AssetErrorCodes.MetadataFieldOutOfRange),
        ["business ownership over 100"] = (AssetType.Business, Sample<BusinessMetadata>() with { OwnershipPercent = 100.5 },
            "Metadata.OwnershipPercent", AssetErrorCodes.MetadataFieldOutOfRange),
        ["business NAICS"] = (AssetType.Business, Sample<BusinessMetadata>() with { NaicsCode = "12345\n" },
            "Metadata.NaicsCode", AssetErrorCodes.MetadataFieldInvalid),
        ["business registration state"] = (AssetType.Business,
            Sample<BusinessMetadata>() with { Registrations = [new StateRegistration { State = "TEX", IsFormationState = true }] },
            "Metadata.Registrations[0].State", AssetErrorCodes.MetadataFieldInvalid),
        ["personal property category"] = (AssetType.PersonalProperty,
            Sample<PersonalPropertyMetadata>() with { Category = (PersonalPropertyCategory)999 },
            "Metadata.Category", AssetErrorCodes.MetadataFieldInvalid),
        ["collectible provenance"] = (AssetType.Collectible, Sample<CollectibleMetadata>() with { Provenance = new string('A', 1001) },
            "Metadata.Provenance", AssetErrorCodes.MetadataFieldMaxLength),
        ["crypto without holdings"] = (AssetType.Cryptocurrency, Sample<CryptocurrencyMetadata>() with { Holdings = [] },
            "Metadata.Holdings", AssetErrorCodes.MetadataFieldRequired),
        ["crypto null holdings"] = (AssetType.Cryptocurrency, Sample<CryptocurrencyMetadata>() with { Holdings = null! },
            "Metadata.Holdings", AssetErrorCodes.MetadataFieldRequired),
        ["crypto quantity"] = (AssetType.Cryptocurrency,
            Sample<CryptocurrencyMetadata>() with { Holdings = [new CryptoHolding { CoinSymbol = "TST", Quantity = double.PositiveInfinity }] },
            "Metadata.Holdings[0].Quantity", AssetErrorCodes.MetadataFieldOutOfRange),
        ["intellectual property royalty"] = (AssetType.IntellectualProperty, Sample<IntellectualPropertyMetadata>() with { RoyaltyRate = 101 },
            "Metadata.RoyaltyRate", AssetErrorCodes.MetadataFieldOutOfRange),
        ["other custom field value"] = (AssetType.Other, CustomField("Shelf", ""),
            "Metadata.CustomFields[0].Value", AssetErrorCodes.MetadataFieldRequired),
        ["other policy number"] = (AssetType.Other, CustomField("Policy number", MARKER),
            "Metadata.CustomFields[0].Key", AssetErrorCodes.MetadataSensitiveValue),
        ["other VIN"] = (AssetType.Other, CustomField("v.i.n.", MARKER),
            "Metadata.CustomFields[0].Key", AssetErrorCodes.MetadataSensitiveValue)
    };

    private static T Sample<T>() where T : IAssetMetadata => AssetTypeSamples.All.Values.OfType<T>().Single();

    private static OtherAssetMetadata CustomField(string key, string value) =>
        new() { CustomFields = [new CustomField { Key = key, Value = value }] };

    /// <summary>Runs both validators, which must agree, and returns their failures.</summary>
    private static List<ValidationFailure> Validate(AssetType type, IAssetMetadata? metadata)
    {
        var create = new CreateAssetRequestValidator().Validate(
            new CreateAssetRequest { Name = "Sample", Type = type, CurrentValue = 1, Metadata = metadata }).Errors;
        var update = new UpdateAssetRequestValidator().Validate(
            new UpdateAssetRequest { Name = "Sample", Type = type, CurrentValue = 1, Metadata = metadata }).Errors;

        update.Select(f => (f.PropertyName, f.ErrorCode)).Should().Equal(create.Select(f => (f.PropertyName, f.ErrorCode)));
        return create;
    }
}
