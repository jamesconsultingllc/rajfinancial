using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Api.Validators;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Contracts;

/// <summary>
///     The JSON the web client is tested against, written by the serializer the API uses.
///     Set <c>UPDATE_CLIENT_FIXTURES=1</c> to rewrite the files after a contract change.
/// </summary>
public sealed class ClientAssetFixtureTests
{
    private const string FIXTURE_FOLDER = "src/Client/src/test/fixtures/assets";
    private const string UPDATE_VARIABLE = "UPDATE_CLIENT_FIXTURES";

    private static readonly DateTime SampleDate = new(2025, 3, 14, 0, 0, 0, DateTimeKind.Utc);

    private const string SampleVersion = "00000000000007d1";

    private static readonly SerializationFactory Serializer = new(
        new ConfigurationBuilder().Build(),
        TestHost.Named("Production"),
        new Mock<ILogger<SerializationFactory>>().Object);

    [Fact]
    public async Task Asset_details_and_their_unchanged_updates_match_the_client_fixtures()
    {
        var fixtures = new JsonObject();
        foreach (var type in Enum.GetValues<AssetType>())
        {
            var response = Detail(type);
            var request = UnchangedUpdate(response);
            (await new UpdateAssetRequestValidator().ValidateAsync(request)).Errors.Should().BeEmpty($"{type} is sent back");
            fixtures[type.ToString()] = new JsonObject
            {
                ["response"] = await ToJsonAsync(response),
                ["request"] = await ToJsonAsync(request)
            };
        }

        AssertMatchesFixture("details.json", fixtures);
    }

    [Fact]
    public async Task Enum_names_match_the_client_fixtures()
    {
        var names = new JsonObject
        {
            [nameof(AssetType)] = await NamesAsync<AssetType>(),
            [nameof(BankAccountType)] = await NamesAsync<BankAccountType>(),
            [nameof(BusinessEntityType)] = await NamesAsync<BusinessEntityType>(),
            [nameof(CollectibleCategory)] = await NamesAsync<CollectibleCategory>(),
            [nameof(CryptoWalletType)] = await NamesAsync<CryptoWalletType>(),
            [nameof(DepreciationMethod)] = await NamesAsync<DepreciationMethod>(),
            [nameof(DividendOption)] = await NamesAsync<DividendOption>(),
            [nameof(HoldingType)] = await NamesAsync<HoldingType>(),
            [nameof(InsurancePolicyType)] = await NamesAsync<InsurancePolicyType>(),
            [nameof(InvestmentAccountType)] = await NamesAsync<InvestmentAccountType>(),
            [nameof(IpStatus)] = await NamesAsync<IpStatus>(),
            [nameof(IpType)] = await NamesAsync<IpType>(),
            [nameof(ItemCondition)] = await NamesAsync<ItemCondition>(),
            [nameof(PersonalPropertyCategory)] = await NamesAsync<PersonalPropertyCategory>(),
            [nameof(PolicyRiderType)] = await NamesAsync<PolicyRiderType>(),
            [nameof(PremiumFrequency)] = await NamesAsync<PremiumFrequency>(),
            [nameof(PropertyType)] = await NamesAsync<PropertyType>(),
            [nameof(RetirementAccountType)] = await NamesAsync<RetirementAccountType>(),
            [nameof(SensitiveFieldOperation)] = await NamesAsync<SensitiveFieldOperation>()
        };

        AssertMatchesFixture("enum-names.json", names);
    }

    [Fact]
    public async Task A_rejected_update_matches_the_client_fixture()
    {
        var request = new UpdateAssetRequest
        {
            Name = "",
            Type = AssetType.Vehicle,
            CurrentValue = -1,
            Metadata = new VehicleMetadata { Make = "", Model = "Sample", Year = 99 },
            Sensitive = new AssetSensitiveChanges
            {
                Vin = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = "TEST" }
            }
        };
        var context = new TestFunctionContext()
            .WithServices(services => services.AddSingleton<IValidator<UpdateAssetRequest>>(new UpdateAssetRequestValidator()));
        context.Items[FunctionContextKeys.RequestBody] =
            System.Text.Encoding.UTF8.GetString(await Serializer.SerializeAsync(request, SerializationFactory.JsonContentType));

        var act = () => context.GetValidatedBodyAsync<UpdateAssetRequest>();
        var failure = (await act.Should().ThrowAsync<RajFinancial.Api.Middleware.ValidationException>()).Which;
        var error = new ApiErrorResponse
        {
            Code = MiddlewareErrorCodes.ValidationFailed, Message = failure.Message, Details = failure.Errors
        };

        AssertMatchesFixture("validation-error.json", await ToJsonAsync(error));
    }

    [Fact]
    public async Task The_list_and_summary_match_the_client_fixtures()
    {
        var page = new AssetPageDto
        {
            Items = [ListItem(AssetType.BankAccount), ListItem(AssetType.Vehicle)],
            NextCursor = "sample-cursor"
        };
        var summary = new PortfolioSummaryDto
        {
            TotalValue = 2469.12,
            TotalAssets = 2,
            DisposedAssets = 1,
            ByType =
            [
                new AssetTypeSummaryDto { Type = AssetType.Vehicle, Count = 1, TotalValue = 1234.56 },
                new AssetTypeSummaryDto { Type = AssetType.BankAccount, Count = 1, TotalValue = 1234.56 }
            ]
        };

        AssertMatchesFixture("list.json", new JsonObject
        {
            ["page"] = await ToJsonAsync(page),
            ["lastPage"] = await ToJsonAsync(new AssetPageDto { Items = [] }),
            ["summary"] = await ToJsonAsync(summary)
        });
    }

    [Fact]
    public async Task Version_and_cursor_errors_match_the_client_fixture()
    {
        var errors = new JsonObject();
        foreach (var code in new[] { AssetErrorCodes.VersionStale, AssetErrorCodes.CursorInvalid, AssetErrorCodes.NotFound })
            errors[code] = await ToJsonAsync(new ApiErrorResponse { Code = code, Message = "Sample message" });

        AssertMatchesFixture("asset-errors.json", errors);
    }

    [Fact]
    public async Task Disposal_requests_responses_and_errors_match_the_client_fixture()
    {
        var request = new DisposeAssetRequest
        {
            DisposalDate = SampleDate, DisposalPrice = 900.5, DisposalNotes = "Synthetic note"
        };
        (await new DisposeAssetRequestValidator().ValidateAsync(request)).Errors.Should().BeEmpty();
        var disposed = Detail(AssetType.Vehicle) with
        {
            IsDisposed = true,
            DisposalDate = request.DisposalDate,
            DisposalPrice = request.DisposalPrice,
            DisposalNotes = request.DisposalNotes
        };
        var tooEarly = FluentActions
            .Invoking(() => AssetDisposalDates.CheckDisposalDate(SampleDate.AddDays(-1), SampleDate))
            .Should().Throw<RajFinancial.Api.Middleware.ValidationException>().Which;

        var fixtures = new JsonObject
        {
            ["request"] = await ToJsonAsync(request),
            ["disposed"] = await ToJsonAsync(disposed),
            [tooEarly.ErrorCode] = await ToJsonAsync(new ApiErrorResponse
            {
                Code = tooEarly.ErrorCode, Message = tooEarly.Message, Details = tooEarly.Errors
            })
        };
        foreach (var code in new[] { AssetErrorCodes.AlreadyDisposed, AssetErrorCodes.NotDisposed })
            fixtures[code] = await ToJsonAsync(new ApiErrorResponse { Code = code, Message = "Sample message" });

        AssertMatchesFixture("disposal.json", fixtures);
    }

    private static AssetDto ListItem(AssetType type)
    {
        var detail = Detail(type);
        return new AssetDto
        {
            Id = detail.Id,
            Name = detail.Name,
            Type = detail.Type,
            CurrentValue = detail.CurrentValue,
            PurchasePrice = detail.PurchasePrice,
            PurchaseDate = detail.PurchaseDate,
            Description = detail.Description,
            Location = detail.Location,
            Sensitive = detail.Sensitive,
            InstitutionName = detail.InstitutionName,
            IsDepreciable = detail.IsDepreciable,
            IsDisposed = detail.IsDisposed,
            HasBeneficiaries = detail.HasBeneficiaries,
            CreatedAt = detail.CreatedAt,
            UpdatedAt = detail.UpdatedAt,
            Metadata = detail.Metadata,
            Version = detail.Version
        };
    }

    private static async Task<JsonNode> ToJsonAsync<T>(T value) =>
        JsonNode.Parse(await Serializer.SerializeAsync(value, SerializationFactory.JsonContentType))!;

    private static Task<JsonNode> NamesAsync<TEnum>() where TEnum : struct, Enum => ToJsonAsync(Enum.GetValues<TEnum>());

    private static AssetDetailDto Detail(AssetType type)
    {
        var hasInstitution = type is AssetType.Investment or AssetType.Retirement or AssetType.BankAccount
            or AssetType.Insurance or AssetType.Cryptocurrency;
        var depreciates = type is AssetType.Vehicle or AssetType.RealEstate or AssetType.Business
            or AssetType.PersonalProperty or AssetType.Collectible;
        var protectedValues = new SensitiveValueSet
        {
            AccountNumber = hasInstitution ? "TEST-ACCOUNT-1234" : null,
            RoutingNumber = type == AssetType.BankAccount ? "000000000" : null,
            Ein = type == AssetType.Business ? "00-0000000" : null,
            Vin = type == AssetType.Vehicle ? "TESTTESTTEST00000" : null
        };

        return new AssetDetailDto
        {
            Id = new Guid((int)type + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            Name = $"Sample {type}",
            Type = type,
            CurrentValue = 1234.56,
            PurchasePrice = 1000,
            PurchaseDate = SampleDate.AddHours(13),
            Description = "Synthetic sample",
            Location = "Sampleville",
            InstitutionName = hasInstitution ? "Test Bank" : null,
            Sensitive = SensitiveValueMask.ToDto(SensitiveValueMask.ToSuffixes(protectedValues).ToJson()),
            MarketValue = 1300.5,
            LastValuationDate = SampleDate,
            IsDepreciable = depreciates,
            DepreciationMethod = depreciates ? DepreciationMethod.StraightLine : null,
            SalvageValue = depreciates ? 100 : null,
            UsefulLifeMonths = depreciates ? 60 : null,
            InServiceDate = depreciates ? SampleDate : null,
            AccumulatedDepreciation = depreciates ? 15 : null,
            BookValue = depreciates ? 985 : null,
            MonthlyDepreciation = depreciates ? 15 : null,
            DepreciationPercentComplete = depreciates ? 1.7 : null,
            IsDisposed = false,
            HasBeneficiaries = false,
            Beneficiaries = [],
            CreatedAt = SampleDate,
            UpdatedAt = SampleDate,
            Metadata = AssetTypeSamples.All[type],
            Version = SampleVersion
        };
    }

    // What the client sends when a stored asset is saved without a change: no protected values.
    private static UpdateAssetRequest UnchangedUpdate(AssetDetailDto asset) => new()
    {
        Name = asset.Name,
        Type = asset.Type,
        CurrentValue = asset.CurrentValue,
        PurchasePrice = asset.PurchasePrice,
        PurchaseDate = asset.PurchaseDate,
        Description = asset.Description,
        Location = asset.Location,
        InstitutionName = asset.InstitutionName,
        MarketValue = asset.MarketValue,
        LastValuationDate = asset.LastValuationDate,
        DepreciationMethod = asset.DepreciationMethod,
        SalvageValue = asset.SalvageValue,
        UsefulLifeMonths = asset.UsefulLifeMonths,
        InServiceDate = asset.InServiceDate,
        Metadata = asset.Metadata
    };

    private static void AssertMatchesFixture(string name, JsonNode actual)
    {
        var path = Path.Combine(RepositoryRoot(), FIXTURE_FOLDER, name);
        if (Environment.GetEnvironmentVariable(UPDATE_VARIABLE) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        File.Exists(path).Should().BeTrue($"{name} is written by running this test with {UPDATE_VARIABLE}=1");
        JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(path)), actual).Should()
            .BeTrue($"{name} must match the contract; rewrite it with {UPDATE_VARIABLE}=1 and update the client");
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "Client")))
            folder = folder.Parent;

        return folder?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
