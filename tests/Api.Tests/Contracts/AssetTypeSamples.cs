using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Contracts;

/// <summary>
///     One fully populated, valid and obviously synthetic metadata record for each asset type.
/// </summary>
internal static class AssetTypeSamples
{
    private static readonly DateTime SampleDate = new(2025, 3, 14, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Samples that all tests share, also at the same time. Never change them.</summary>
    public static IReadOnlyDictionary<AssetType, IAssetMetadata> All { get; } = Create();

    /// <summary>Builds samples of its own for a test that changes them.</summary>
    public static IReadOnlyDictionary<AssetType, IAssetMetadata> Create() => new Dictionary<AssetType, IAssetMetadata>
    {
        [AssetType.Vehicle] = new VehicleMetadata
        {
            Make = "Test Motors", Model = "Sample", Year = 2024, Mileage = 1200, Color = "Blue", LicensePlate = "TEST-1"
        },
        [AssetType.RealEstate] = new RealEstateMetadata
        {
            Address = "1 Test Street", Address2 = "Unit 2", City = "Sampleville", State = "TX", ZipCode = "00000",
            Country = "US", PropertyType = PropertyType.SingleFamily, SquareFeet = 1800, YearBuilt = 1999,
            LotSizeAcres = 0.25, Bedrooms = 3, Bathrooms = 2.5
        },
        [AssetType.Investment] = new InvestmentMetadata
        {
            AccountType = InvestmentAccountType.Rsu,
            Holdings =
            [
                new Holding { Ticker = "TEST", Name = "Test Fund", HoldingType = HoldingType.Etf, Shares = 1.5, CostBasis = 100, CurrentPrice = 90.5 }
            ],
            GrantDate = SampleDate, TotalSharesGranted = 100, SharesVested = 25,
            VestingSchedule = [new VestingEvent { Date = SampleDate, Shares = 12.5 }],
            Ticker = "TEST", GrantPricePerShare = 10.25
        },
        [AssetType.Retirement] = new RetirementMetadata
        {
            AccountType = RetirementAccountType.RothIra,
            EmployerMatchTiers = [new EmployerMatchTier { MatchPercent = 100, OnFirst = 3 }],
            VestingPercent = 60, VestingScheduleMonths = 48, ProjectedAnnualContribution = 5000, Salary = 90000
        },
        [AssetType.BankAccount] = new BankAccountMetadata
        {
            BankAccountType = BankAccountType.Cd, Apy = 4.5, MaturityDate = SampleDate, Term = 12, IsJointAccount = true
        },
        [AssetType.Insurance] = new InsuranceMetadata
        {
            PolicyType = InsurancePolicyType.WholeLife, CashValue = 1000, DeathBenefit = 250000, PremiumAmount = 120.5,
            PremiumFrequency = PremiumFrequency.SemiAnnually, PolicyStartDate = SampleDate, PolicyEndDate = SampleDate.AddYears(20),
            Riders = [new PolicyRider { RiderType = PolicyRiderType.Other, Name = "Test rider", Value = 10, AnnualCost = 1 }],
            DividendOption = DividendOption.CashPayment, AnnualDividend = 42
        },
        [AssetType.Business] = new BusinessMetadata
        {
            EntityType = BusinessEntityType.Partnership, OwnershipPercent = 33.3, NaicsCode = "000000", DunsNumber = "000000000",
            Industry = "Testing", AnnualRevenue = 100000, NumberOfEmployees = 4, FoundedDate = SampleDate,
            Registrations = [new StateRegistration { State = "DE", SosNumber = "TEST-1", FilingDate = SampleDate, IsFormationState = true }]
        },
        [AssetType.PersonalProperty] = new PersonalPropertyMetadata
        {
            Category = PersonalPropertyCategory.Other, CustomCategory = "Sample", Condition = ItemCondition.Good,
            SerialNumber = "TEST-1", Brand = "Test", ModelNumber = "T1", AppraiserName = "Test Appraiser",
            LastAppraisalDate = SampleDate, InsuredValue = 500
        },
        [AssetType.Collectible] = new CollectibleMetadata
        {
            Category = CollectibleCategory.Other, CustomCategory = "Sample", Condition = ItemCondition.Mint,
            Provenance = "Test collection", SerialNumber = "TEST-1", CertificationBody = "Test Body",
            CertificationNumber = "TEST-2", Grade = "10", Edition = "1st", Artist = "Test Artist",
            AppraiserName = "Test Appraiser", LastAppraisalDate = SampleDate, InsuredValue = 500
        },
        [AssetType.Cryptocurrency] = new CryptocurrencyMetadata
        {
            WalletType = CryptoWalletType.HardwareWallet,
            Holdings =
            [
                new CryptoHolding { CoinSymbol = "TST", CoinName = "Testcoin", Quantity = 0.00000001, CostBasis = 1, CurrentPrice = 2, IsStaking = true, StakingApy = 3.5 }
            ]
        },
        [AssetType.IntellectualProperty] = new IntellectualPropertyMetadata
        {
            IpType = IpType.Patent, RegistrationNumber = "TEST-1", Jurisdiction = "US", FilingDate = SampleDate,
            IssueDate = SampleDate, ExpirationDate = SampleDate.AddYears(20), Status = IpStatus.Active,
            Licensee = "Test Licensee", RoyaltyRate = 5, AnnualRevenue = 1000
        },
        [AssetType.Other] = new OtherAssetMetadata
        {
            Category = "Sample", CustomFields = [new CustomField { Key = "Shelf", Value = "B4" }]
        }
    };

    /// <summary>The types as theory data.</summary>
    public static TheoryData<AssetType> Types => new(Enum.GetValues<AssetType>());
}
