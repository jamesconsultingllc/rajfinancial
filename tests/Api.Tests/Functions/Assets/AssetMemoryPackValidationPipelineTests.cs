// ============================================================================
// RAJ Financial - Asset MemoryPack Request Validation Pipeline Tests (AB#483)
// ============================================================================
// Drives Asset create/update request bodies through the real shared request
// pipeline used in production:
//   ContentNegotiationMiddleware -> ValidationMiddleware -> AssetFunctions
//   -> GetValidatedBodyAsync<T>() -> registered FluentValidation validator
// with the real SerializationFactory and the production validator registration
// (AddApplicationValidators). Proves that MemoryPack bodies are deserialized
// from the raw request bytes and validated exactly like JSON bodies, instead of
// being misread as a UTF-8 string and rejected as "Request body is required".
// All fixtures are synthetic.
// ============================================================================

using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using FluentValidation;
using MemoryPack;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Net.Http.Headers;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Functions.Assets;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;
using ValidationException = RajFinancial.Api.Middleware.ValidationException;

namespace RajFinancial.Api.Tests.Functions.Assets;

/// <summary>
///     Regression tests for AB#483: Asset request bodies sent as MemoryPack must reach the
///     registered FluentValidation validators through the shared middleware pipeline.
/// </summary>
public class AssetMemoryPackValidationPipelineTests
{
    // SerializationFactory reads this key as a literal; production exposes no shared constant for it.
    private const string ENVIRONMENT_SETTING = "AZURE_FUNCTIONS_ENVIRONMENT";
    private const string BODY_REQUIRED_MESSAGE = "Request body is required";
    private const string SYNTHETIC_VIN = "SYNTHETIC00000483";
    private const string SYNTHETIC_LICENSE_PLATE = "SYN-483";
    private const string CREATE_ACCOUNT_NUMBER = "SYN-0483";
    private const string UPDATE_ACCOUNT_NUMBER = "SYN-0483-U";
    private const int UNDEFINED_ASSET_TYPE_VALUE = 999;
    private const double SYNTHETIC_PURCHASE_PRICE = 42_000d;
    private const string SYNTHETIC_INSTITUTION_NAME = "Synthetic Credit Union";
    private const string MISSING_ASSET_NAME = "";
    private const double NEGATIVE_CURRENT_VALUE = -1d;
    private const double VALID_CURRENT_VALUE = 1_000d;
    private const int SYNTHETIC_VEHICLE_YEAR = 2023;
    private const int SYNTHETIC_VEHICLE_MILEAGE = 12_345;
    private const double CREATE_CURRENT_VALUE = 31_250.75d;
    private const double CREATE_SALVAGE_VALUE = 6_000d;
    private const int CREATE_USEFUL_LIFE_MONTHS = 60;
    private const double CREATE_MARKET_VALUE = 30_500d;
    private const double UPDATE_CURRENT_VALUE = 29_900.5d;
    private const double UPDATE_SALVAGE_VALUE = 5_500d;
    private const int UPDATE_USEFUL_LIFE_MONTHS = 72;
    private const double UPDATE_MARKET_VALUE = 29_000d;

    private static readonly Guid TestUserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000483");
    private static readonly Guid TestAssetId = Guid.Parse("bbbb0000-0000-0000-0000-000000000483");
    private static readonly DateTime SyntheticPurchaseDate = new(2023, 3, 14, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SyntheticInServiceDate = new(2023, 4, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CreateValuationDate = new(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime UpdateValuationDate = new(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SyntheticCreatedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly string[] NameAndCurrentValueFields =
        [nameof(CreateAssetRequest.Name), nameof(CreateAssetRequest.CurrentValue)];

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly SerializationFactory DevelopmentSerialization = CreateSerializationFactory(Environments.Development);

    private readonly Mock<IAssetService> assetService = new();

    // Used both for request bodies and for the response formats a client can accept.
    public static TheoryData<string> WireContentTypes => new()
    {
        SerializationFactory.MemoryPackContentType,
        SerializationFactory.JsonContentType
    };

    public static TheoryData<CreateAssetRequest, string[]> InvalidMemoryPackCreateRequests => new()
    {
        {
            new CreateAssetRequest { Name = "Synthetic Vehicle", Type = AssetType.Vehicle, CurrentValue = VALID_CURRENT_VALUE, DepreciationMethod = DepreciationMethod.StraightLine },
            [nameof(CreateAssetRequest.UsefulLifeMonths)]
        },
        {
            new CreateAssetRequest { Name = "Synthetic Unknown Type", Type = (AssetType)UNDEFINED_ASSET_TYPE_VALUE, CurrentValue = VALID_CURRENT_VALUE },
            [nameof(CreateAssetRequest.Type)]
        },
        {
            // NaN cannot be expressed in JSON; only a binary body can carry it.
            new CreateAssetRequest { Name = "Synthetic NaN Value", Type = AssetType.BankAccount, CurrentValue = double.NaN },
            [nameof(CreateAssetRequest.CurrentValue)]
        }
    };

    // MemoryPack writes the same one-byte null marker for any nullable object type, so these bodies
    // serve both the create and the update endpoint.
    public static TheoryData<string, byte[]> MemoryPackBodiesWithoutARequestObject => new()
    {
        { "null object", MemoryPackSerializer.Serialize<CreateAssetRequest?>(null) },
        { "empty body", [] }
    };


    // =========================================================================
    // POST /api/assets
    // =========================================================================

    [Fact]
    public async Task CreateAsset_valid_MemoryPack_body_reaches_service_with_every_field_intact()
    {
        var original = FullyPopulatedCreateRequest();
        CreateAssetRequest? received = null;
        assetService
            .Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()))
            .Callback<Guid, CreateAssetRequest>((_, request) => received = request)
            .ReturnsAsync(SyntheticAssetDto(original.Name));
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(original), SerializationFactory.MemoryPackContentType);

        var response = await RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        received.Should().Be(original);
        received!.Metadata.Should().BeOfType<VehicleMetadata>().Which.Should().Be(original.Metadata);
        AssertUtcDates(received.PurchaseDate, received.InServiceDate, received.LastValuationDate);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.GetValues(HttpHeaderNames.ContentType).Should().Equal(SerializationFactory.JsonContentType);
        context.Items.Should().NotContainKey(FunctionContextKeys.RequestBody,
            "binary MemoryPack bytes must not be decoded into the JSON-only UTF-8 body string");
        context.Items[FunctionContextKeys.RequestContentType].Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Theory]
    [MemberData(nameof(WireContentTypes))]
    public async Task CreateAsset_invalid_body_is_rejected_by_registered_validator_with_field_errors(string contentType)
    {
        var invalid = new CreateAssetRequest { Name = MISSING_ASSET_NAME, Type = AssetType.BankAccount, CurrentValue = NEGATIVE_CURRENT_VALUE };
        var (context, request) = CreatePipelineContext(Serialize(invalid, contentType), contentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        await AssertRejectedWithRegisteredValidatorErrorsAsync(rejection.Which, context, invalid, NameAndCurrentValueFields);
        assetService.Verify(s => s.CreateAssetAsync(It.IsAny<Guid>(), It.IsAny<CreateAssetRequest>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(InvalidMemoryPackCreateRequests))]
    public async Task CreateAsset_MemoryPack_body_breaking_a_rule_reports_only_that_field(
        CreateAssetRequest invalid, string[] expectedFields)
    {
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(invalid), SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        await AssertRejectedWithRegisteredValidatorErrorsAsync(rejection.Which, context, invalid, expectedFields);
        assetService.Verify(s => s.CreateAssetAsync(It.IsAny<Guid>(), It.IsAny<CreateAssetRequest>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(MemoryPackBodiesWithoutARequestObject))]
    public async Task CreateAsset_MemoryPack_body_without_a_request_object_is_rejected_as_missing(
        string payload, byte[] body)
    {
        var (context, request) = CreatePipelineContext(body, SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        (await act.Should().ThrowAsync<ValidationException>($"a {payload} must not reach the service"))
            .WithMessage(BODY_REQUIRED_MESSAGE);
        assetService.Verify(s => s.CreateAssetAsync(It.IsAny<Guid>(), It.IsAny<CreateAssetRequest>()), Times.Never);
    }

    // In production the negotiated format is the only thing that makes the response MemoryPack: without
    // it the response helper falls back to JSON. Contrasting both accepted formats proves negotiation ran.
    [Theory]
    [MemberData(nameof(WireContentTypes))]
    public async Task CreateAsset_MemoryPack_request_in_production_gets_the_response_format_it_accepts(string accept)
    {
        var production = CreateSerializationFactory(Environments.Production);
        var created = SyntheticAssetDto("Synthetic Production Asset");
        assetService
            .Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()))
            .ReturnsAsync(created);
        var body = new CreateAssetRequest { Name = created.Name, Type = created.Type, CurrentValue = created.CurrentValue };
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(body), SerializationFactory.MemoryPackContentType, accept, production);

        var response = await RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx), production);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.GetValues(HttpHeaderNames.ContentType).Should().Equal(accept);
        response.Body.Position = 0;
        using var buffer = new MemoryStream();
        await response.Body.CopyToAsync(buffer);
        // Decoded with MemoryPack / System.Text.Json directly, not the SerializationFactory under test.
        Deserialize<AssetDto>(buffer.ToArray(), accept).Should().Be(created);
    }

    // =========================================================================
    // PUT /api/assets/{id}
    // =========================================================================

    [Fact]
    public async Task UpdateAsset_valid_MemoryPack_body_reaches_service_with_every_field_intact()
    {
        var original = FullyPopulatedUpdateRequest();
        UpdateAssetRequest? received = null;
        assetService
            .Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>()))
            .Callback<Guid, Guid, UpdateAssetRequest>((_, _, request) => received = request)
            .ReturnsAsync(SyntheticAssetDto(original.Name));
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(original), SerializationFactory.MemoryPackContentType);

        var response = await RunPipelineAsync(
            context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        received.Should().Be(original);
        received!.Metadata.Should().BeOfType<VehicleMetadata>().Which.Should().Be(original.Metadata);
        AssertUtcDates(received.PurchaseDate, received.InServiceDate, received.LastValuationDate);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.GetValues(HttpHeaderNames.ContentType).Should().Equal(SerializationFactory.JsonContentType);
        context.Items.Should().NotContainKey(FunctionContextKeys.RequestBody);
    }

    [Theory]
    [MemberData(nameof(WireContentTypes))]
    public async Task UpdateAsset_invalid_body_is_rejected_by_registered_validator_with_field_errors(string contentType)
    {
        var invalid = new UpdateAssetRequest { Name = MISSING_ASSET_NAME, Type = AssetType.RealEstate, CurrentValue = NEGATIVE_CURRENT_VALUE };
        var (context, request) = CreatePipelineContext(Serialize(invalid, contentType), contentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        await AssertRejectedWithRegisteredValidatorErrorsAsync(rejection.Which, context, invalid, NameAndCurrentValueFields);
        assetService.Verify(
            s => s.UpdateAssetAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<UpdateAssetRequest>()),
            Times.Never);
    }

    [Theory]
    [MemberData(nameof(MemoryPackBodiesWithoutARequestObject))]
    public async Task UpdateAsset_MemoryPack_body_without_a_request_object_is_rejected_as_missing(
        string payload, byte[] body)
    {
        var (context, request) = CreatePipelineContext(body, SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        (await act.Should().ThrowAsync<ValidationException>($"a {payload} must not reach the service"))
            .WithMessage(BODY_REQUIRED_MESSAGE);
        assetService.Verify(
            s => s.UpdateAssetAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<UpdateAssetRequest>()),
            Times.Never);
    }

    // =========================================================================
    // Pipeline helpers
    // =========================================================================

    /// <summary>
    ///     Asserts the pipeline rejected <paramref name="request"/> with exactly what the registered
    ///     validator reports for it: the expected fields, each field's non-blank messages in order, and
    ///     the first message as the exception message (never the generic missing-body message).
    /// </summary>
    private static async Task AssertRejectedWithRegisteredValidatorErrorsAsync<T>(
        ValidationException rejection, FunctionContext context, T request, IReadOnlyCollection<string> expectedFields)
    {
        var validation = await context.InstanceServices.GetRequiredService<IValidator<T>>().ValidateAsync(request);
        var expectedMessages = validation.Errors
            .GroupBy(error => error.PropertyName)
            .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToList());
        expectedMessages.Keys.Should().BeEquivalentTo(expectedFields, "the fixture must break exactly the intended rules");

        rejection.Message.Should().Be(validation.Errors[0].ErrorMessage).And.NotBe(BODY_REQUIRED_MESSAGE);
        rejection.Errors.Should().NotBeNull();
        rejection.Errors!.Keys.Should().BeEquivalentTo(expectedFields);
        foreach (var (field, messages) in rejection.Errors)
        {
            messages.Should().BeAssignableTo<IEnumerable<string>>()
                .Which.Should().Equal(expectedMessages[field])
                .And.OnlyContain(message => !string.IsNullOrWhiteSpace(message), $"field '{field}' needs real messages");
        }
    }

    private static void AssertUtcDates(params DateTime?[] dates) =>
        dates.Should().AllSatisfy(date => date.Should().NotBeNull().And.Subject!.Value.Kind.Should().Be(DateTimeKind.Utc));

    private static (TestFunctionContext Context, HttpRequestData Request) CreatePipelineContext(
        byte[] body,
        string contentType,
        string accept = SerializationFactory.JsonContentType,
        SerializationFactory? serialization = null)
    {
        var factory = serialization ?? DevelopmentSerialization;
        var context = new TestFunctionContext { FunctionDefinitionValue = new StubFunctionDefinition() }
            .WithAuthentication(TestUserId)
            .WithServices(services =>
            {
                services.AddSingleton<ISerializationFactory>(factory);
                services.AddApplicationValidators();
            });

        var request = context.CreateMockHttpRequest();
        request.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection
        {
            { HttpHeaderNames.ContentType, contentType },
            { HeaderNames.Accept, accept }
        });
        request.SetupGet(r => r.Body).Returns(new MemoryStream(body));

        return (context, request.Object);
    }

    private async Task<HttpResponseData> RunPipelineAsync(
        FunctionContext context,
        Func<AssetFunctions, FunctionContext, Task<HttpResponseData>> function,
        SerializationFactory? serialization = null)
    {
        var factory = serialization ?? DevelopmentSerialization;
        var sut = new AssetFunctions(assetService.Object, factory, NullLogger<AssetFunctions>.Instance);
        HttpResponseData? response = null;
        var contentNegotiation = new ContentNegotiationMiddleware(
            NullLogger<ContentNegotiationMiddleware>.Instance, factory);
        var validation = new ValidationMiddleware(NullLogger<ValidationMiddleware>.Instance);

        await contentNegotiation.Invoke(
            context,
            negotiated => validation.Invoke(negotiated, async validated => response = await function(sut, validated)));

        return response ?? throw new InvalidOperationException("The function did not produce a response.");
    }

    private static byte[] Serialize<T>(T body, string contentType) =>
        contentType == SerializationFactory.MemoryPackContentType
            ? MemoryPackSerializer.Serialize(body)
            : JsonSerializer.SerializeToUtf8Bytes(body, WireJsonOptions);

    private static T? Deserialize<T>(byte[] bytes, string contentType) =>
        contentType == SerializationFactory.MemoryPackContentType
            ? MemoryPackSerializer.Deserialize<T>(bytes)
            : JsonSerializer.Deserialize<T>(bytes, WireJsonOptions);

    private static SerializationFactory CreateSerializationFactory(string environment) => new(
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ENVIRONMENT_SETTING] = environment })
            .Build(),
        NullLogger<SerializationFactory>.Instance);

    // =========================================================================
    // Synthetic fixtures
    // =========================================================================

    private static CreateAssetRequest FullyPopulatedCreateRequest() => new()
    {
        Name = "Synthetic Fleet Vehicle",
        Type = AssetType.Vehicle,
        CurrentValue = CREATE_CURRENT_VALUE,
        PurchasePrice = SYNTHETIC_PURCHASE_PRICE,
        PurchaseDate = SyntheticPurchaseDate,
        Description = "Synthetic AB#483 fixture",
        Location = "Synthetic Garage 1",
        AccountNumber = CREATE_ACCOUNT_NUMBER,
        InstitutionName = SYNTHETIC_INSTITUTION_NAME,
        DepreciationMethod = DepreciationMethod.StraightLine,
        SalvageValue = CREATE_SALVAGE_VALUE,
        UsefulLifeMonths = CREATE_USEFUL_LIFE_MONTHS,
        InServiceDate = SyntheticInServiceDate,
        MarketValue = CREATE_MARKET_VALUE,
        LastValuationDate = CreateValuationDate,
        Metadata = SyntheticVehicleMetadata()
    };

    private static UpdateAssetRequest FullyPopulatedUpdateRequest() => new()
    {
        Name = "Synthetic Fleet Vehicle (Updated)",
        Type = AssetType.Vehicle,
        CurrentValue = UPDATE_CURRENT_VALUE,
        PurchasePrice = SYNTHETIC_PURCHASE_PRICE,
        PurchaseDate = SyntheticPurchaseDate,
        Description = "Synthetic AB#483 fixture (updated)",
        Location = "Synthetic Garage 2",
        AccountNumber = UPDATE_ACCOUNT_NUMBER,
        InstitutionName = SYNTHETIC_INSTITUTION_NAME,
        DepreciationMethod = DepreciationMethod.DecliningBalance,
        SalvageValue = UPDATE_SALVAGE_VALUE,
        UsefulLifeMonths = UPDATE_USEFUL_LIFE_MONTHS,
        InServiceDate = SyntheticInServiceDate,
        MarketValue = UPDATE_MARKET_VALUE,
        LastValuationDate = UpdateValuationDate,
        Metadata = SyntheticVehicleMetadata()
    };

    private static VehicleMetadata SyntheticVehicleMetadata() => new()
    {
        Vin = SYNTHETIC_VIN,
        Make = "Synthetic Motors",
        Model = "Test Model",
        Year = SYNTHETIC_VEHICLE_YEAR,
        Mileage = SYNTHETIC_VEHICLE_MILEAGE,
        Color = "Grey",
        LicensePlate = SYNTHETIC_LICENSE_PLATE
    };

    private static AssetDto SyntheticAssetDto(string name) => new()
    {
        Id = TestAssetId,
        Name = name,
        Type = AssetType.Vehicle,
        CurrentValue = VALID_CURRENT_VALUE,
        IsDepreciable = true,
        IsDisposed = false,
        HasBeneficiaries = false,
        CreatedAt = SyntheticCreatedAt
    };

    private sealed class StubFunctionDefinition : FunctionDefinition
    {
        public override string PathToAssembly => string.Empty;
        public override string EntryPoint => string.Empty;
        public override string Id => Name;
        public override string Name => "AssetMemoryPackValidationPipeline";
        public override IImmutableDictionary<string, BindingMetadata> InputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override IImmutableDictionary<string, BindingMetadata> OutputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override ImmutableArray<FunctionParameter> Parameters { get; } =
            ImmutableArray<FunctionParameter>.Empty;
    }
}
