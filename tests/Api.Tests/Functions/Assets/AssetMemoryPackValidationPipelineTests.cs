// ============================================================================
// RAJ Financial - Asset MemoryPack Request Validation Pipeline Tests (AB#483)
// ============================================================================
// Drives Asset create/update request bodies through the real shared request
// pipeline used in production:
//   ContentNegotiationMiddleware -> ValidationMiddleware -> AssetFunctions
//   -> GetValidatedBodyAsync<T>() -> registered FluentValidation validator
// with the real SerializationFactory and the production validator registration
// (AddApplicationValidators). Each registered Asset validator is wrapped so the
// tests see exactly which request the pipeline asked it to validate and what it
// reported. Proves that MemoryPack bodies are deserialized from the raw request
// bytes and validated exactly like JSON bodies, instead of being misread as a
// UTF-8 string and rejected as "Request body is required".
// Response shape, status codes and content negotiation belong to the BDD
// integration tier (tests/Api.Tests/AGENTS.md) and are not asserted here.
// All fixtures are synthetic.
// ============================================================================

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using FluentValidation;
using FluentValidation.Results;
using MemoryPack;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Functions.Assets;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Tests.Contracts;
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
public sealed class AssetMemoryPackValidationPipelineTests : IDisposable
{
    private const string BODY_REQUIRED_MESSAGE = "Request body is required";

    // The client-facing messages of the Asset create/update validator rules these fixtures break.
    // Pinned here so a generic validator message fails the test instead of being echoed back.
    private const string NAME_REQUIRED_MESSAGE = "Asset name is required";
    private const string INVALID_TYPE_MESSAGE = "Invalid asset type";
    private const string NEGATIVE_CURRENT_VALUE_MESSAGE = "Current value must be greater than or equal to zero";
    private const string USEFUL_LIFE_REQUIRED_MESSAGE = "Useful life is required when a depreciation method is specified";

    private const string SYNTHETIC_VIN = "TESTV1N0000000483";
    private const string SYNTHETIC_LICENSE_PLATE = "SYN-483";
    private const string CREATE_ACCOUNT_NUMBER = "SYN-0483";
    private const string UPDATE_ACCOUNT_NUMBER = "SYN-0483-U";
    private const string MISSING_USEFUL_LIFE_ASSET_NAME = "Synthetic Vehicle";
    private const string UNDEFINED_TYPE_ASSET_NAME = "Synthetic Unknown Type";
    private const string NAN_VALUE_ASSET_NAME = "Synthetic NaN Value";
    private const int UNDEFINED_ASSET_TYPE_VALUE = 999;
    private const double SYNTHETIC_PURCHASE_PRICE = 42_000d;
    private const string SYNTHETIC_INSTITUTION_NAME = "Synthetic Credit Union";
    private const string CREATE_ASSET_NAME = "Synthetic Fleet Vehicle";
    private const string CREATE_DESCRIPTION = "Synthetic AB#483 fixture";
    private const string CREATE_LOCATION = "Synthetic Garage 1";
    private const string UPDATE_ASSET_NAME = "Synthetic Fleet Vehicle (Updated)";
    private const string UPDATE_DESCRIPTION = "Synthetic AB#483 fixture (updated)";
    private const string UPDATE_LOCATION = "Synthetic Garage 2";
    private const string SYNTHETIC_VEHICLE_MAKE = "Synthetic Motors";
    private const string SYNTHETIC_VEHICLE_MODEL = "Test Model";
    private const string SYNTHETIC_VEHICLE_COLOR = "Grey";
    private const string VERSION = "00000000000007d1";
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

    // Expected field errors, keyed by property name. Create and update requests share these property names.
    private static readonly IReadOnlyDictionary<string, string[]> NameAndCurrentValueErrors = new Dictionary<string, string[]>
    {
        [nameof(CreateAssetRequest.Name)] = [NAME_REQUIRED_MESSAGE],
        [nameof(CreateAssetRequest.CurrentValue)] = [NEGATIVE_CURRENT_VALUE_MESSAGE]
    };

    private static readonly IReadOnlyDictionary<string, string[]> UsefulLifeRequiredErrors = new Dictionary<string, string[]>
    {
        [nameof(CreateAssetRequest.UsefulLifeMonths)] = [USEFUL_LIFE_REQUIRED_MESSAGE]
    };

    private static readonly IReadOnlyDictionary<string, string[]> InvalidTypeErrors = new Dictionary<string, string[]>
    {
        [nameof(CreateAssetRequest.Type)] = [INVALID_TYPE_MESSAGE]
    };

    private static readonly IReadOnlyDictionary<string, string[]> NegativeCurrentValueErrors = new Dictionary<string, string[]>
    {
        [nameof(CreateAssetRequest.CurrentValue)] = [NEGATIVE_CURRENT_VALUE_MESSAGE]
    };

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    // Request deserialization does not depend on the hosting environment, so the factory keeps its defaults.
    private static readonly SerializationFactory Serialization = new(
        new ConfigurationBuilder().Build(), TestHost.Named("Production"), NullLogger<SerializationFactory>.Instance);

    private readonly Mock<IAssetService> assetService = new();
    private readonly List<RecordedValidation> validations = [];
    private ServiceProvider? rootServices;
    private IServiceScope? invocationScope;
    private MemoryStream? requestBody;

    public void Dispose()
    {
        requestBody?.Dispose();
        invocationScope?.Dispose();
        rootServices?.Dispose();
    }

    public static TheoryData<string> RequestContentTypes => new()
    {
        SerializationFactory.MemoryPackContentType,
        SerializationFactory.JsonContentType
    };

    // Single-rule cases sent as MemoryPack. NaN cannot be expressed in JSON, so only a binary body can carry that one.
    public static TheoryData<CreateAssetRequest, IReadOnlyDictionary<string, string[]>> InvalidMemoryPackCreateRequests => new()
    {
        {
            new CreateAssetRequest { Name = MISSING_USEFUL_LIFE_ASSET_NAME, Type = AssetType.Vehicle, CurrentValue = VALID_CURRENT_VALUE, DepreciationMethod = DepreciationMethod.StraightLine },
            UsefulLifeRequiredErrors
        },
        {
            new CreateAssetRequest { Name = UNDEFINED_TYPE_ASSET_NAME, Type = (AssetType)UNDEFINED_ASSET_TYPE_VALUE, CurrentValue = VALID_CURRENT_VALUE },
            InvalidTypeErrors
        },
        {
            new CreateAssetRequest { Name = NAN_VALUE_ASSET_NAME, Type = AssetType.BankAccount, CurrentValue = double.NaN },
            NegativeCurrentValueErrors
        }
    };

    // UpdateAssetRequestValidator is a separate class with the same rules, so it gets the same cases.
    public static TheoryData<UpdateAssetRequest, IReadOnlyDictionary<string, string[]>> InvalidMemoryPackUpdateRequests => new()
    {
        {
            new UpdateAssetRequest { Name = MISSING_USEFUL_LIFE_ASSET_NAME, Type = AssetType.Vehicle, CurrentValue = VALID_CURRENT_VALUE, DepreciationMethod = DepreciationMethod.StraightLine },
            UsefulLifeRequiredErrors
        },
        {
            new UpdateAssetRequest { Name = UNDEFINED_TYPE_ASSET_NAME, Type = (AssetType)UNDEFINED_ASSET_TYPE_VALUE, CurrentValue = VALID_CURRENT_VALUE },
            InvalidTypeErrors
        },
        {
            new UpdateAssetRequest { Name = NAN_VALUE_ASSET_NAME, Type = AssetType.BankAccount, CurrentValue = double.NaN },
            NegativeCurrentValueErrors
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
    public async Task CreateAsset_valid_MemoryPack_body_is_validated_and_reaches_service_with_every_field_intact()
    {
        var original = FullyPopulatedCreateRequest();
        CreateAssetRequest? received = null;
        assetService
            .Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()))
            .Callback<Guid, CreateAssetRequest>((_, request) => received = request)
            .ReturnsAsync(SyntheticAssetDto(original.Name));
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(original), SerializationFactory.MemoryPackContentType);

        await RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var validated = AssertRegisteredValidatorAccepted(original);
        received.Should().BeSameAs(validated, "the service must get the instance the validator approved");
        assetService.Verify(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()), Times.Once);
        assetService.VerifyNoOtherCalls();
        received!.Metadata.Should().BeOfType<VehicleMetadata>().Which.Should().Be(original.Metadata);
        AssertUtcDates(received.PurchaseDate, received.InServiceDate, received.LastValuationDate);
        context.Items.Should().NotContainKey(FunctionContextKeys.RequestBody,
            "binary MemoryPack bytes must not be decoded into the JSON-only UTF-8 body string");
        context.Items[FunctionContextKeys.RequestContentType].Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Theory]
    [MemberData(nameof(RequestContentTypes))]
    public async Task CreateAsset_invalid_body_is_rejected_by_registered_validator_with_field_errors(string contentType)
    {
        var invalid = new CreateAssetRequest { Name = MISSING_ASSET_NAME, Type = AssetType.BankAccount, CurrentValue = NEGATIVE_CURRENT_VALUE };
        var (context, request) = CreatePipelineContext(Serialize(invalid, contentType), contentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        AssertRejectedByRegisteredValidator(rejection.Which, invalid, NameAndCurrentValueErrors);
        AssertServiceNeverCalled();
    }

    [Theory]
    [MemberData(nameof(InvalidMemoryPackCreateRequests))]
    public async Task CreateAsset_MemoryPack_body_breaking_a_rule_reports_only_that_field(
        CreateAssetRequest invalid, IReadOnlyDictionary<string, string[]> expectedErrors)
    {
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(invalid), SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        AssertRejectedByRegisteredValidator(rejection.Which, invalid, expectedErrors);
        AssertServiceNeverCalled();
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
        validations.Should().BeEmpty("a missing body is rejected before validation");
        AssertServiceNeverCalled();
    }

    // =========================================================================
    // PUT /api/assets/{id}
    // =========================================================================

    [Fact]
    public async Task UpdateAsset_valid_MemoryPack_body_is_validated_and_reaches_service_with_every_field_intact()
    {
        var original = FullyPopulatedUpdateRequest();
        UpdateAssetRequest? received = null;
        assetService
            .Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION))
            .Callback<Guid, Guid, UpdateAssetRequest, string>((_, _, request, _) => received = request)
            .ReturnsAsync(SyntheticAssetDto(original.Name));
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(original), SerializationFactory.MemoryPackContentType);

        await RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        var validated = AssertRegisteredValidatorAccepted(original);
        received.Should().BeSameAs(validated, "the service must get the instance the validator approved");
        assetService.Verify(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION), Times.Once);
        assetService.VerifyNoOtherCalls();
        received!.Metadata.Should().BeOfType<VehicleMetadata>().Which.Should().Be(original.Metadata);
        AssertUtcDates(received.PurchaseDate, received.InServiceDate, received.LastValuationDate);
        context.Items.Should().NotContainKey(FunctionContextKeys.RequestBody);
        context.Items[FunctionContextKeys.RequestContentType].Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Theory]
    [MemberData(nameof(RequestContentTypes))]
    public async Task UpdateAsset_invalid_body_is_rejected_by_registered_validator_with_field_errors(string contentType)
    {
        var invalid = new UpdateAssetRequest { Name = MISSING_ASSET_NAME, Type = AssetType.RealEstate, CurrentValue = NEGATIVE_CURRENT_VALUE };
        var (context, request) = CreatePipelineContext(Serialize(invalid, contentType), contentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        AssertRejectedByRegisteredValidator(rejection.Which, invalid, NameAndCurrentValueErrors);
        AssertServiceNeverCalled();
    }

    [Theory]
    [MemberData(nameof(InvalidMemoryPackUpdateRequests))]
    public async Task UpdateAsset_MemoryPack_body_breaking_a_rule_reports_only_that_field(
        UpdateAssetRequest invalid, IReadOnlyDictionary<string, string[]> expectedErrors)
    {
        var (context, request) = CreatePipelineContext(
            MemoryPackSerializer.Serialize(invalid), SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        var rejection = await act.Should().ThrowAsync<ValidationException>();
        AssertRejectedByRegisteredValidator(rejection.Which, invalid, expectedErrors);
        AssertServiceNeverCalled();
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
        validations.Should().BeEmpty("a missing body is rejected before validation");
        AssertServiceNeverCalled();
    }

    // =========================================================================
    // Metadata and protected values in JSON bodies
    // =========================================================================

    public static TheoryData<string, string> MalformedTypeDetails => new()
    {
        { "unknown discriminator", """ "metadata":{"type":"Spaceship","make":"Test"} """ },
        { "missing discriminator", """ "metadata":{"make":"Test","model":"Test","year":2024} """ },
        { "discriminator of the wrong kind", """ "metadata":{"type":7} """ },
        { "missing required member", """ "metadata":{"type":"Vehicle","make":"Test"} """ },
        { "wrong member type", """ "metadata":{"type":"Vehicle","make":"Test","model":"Test","year":"soon"} """ },
        { "metadata is not an object", """ "metadata":"Vehicle" """ },
        { "VIN in metadata", """ "metadata":{"type":"Vehicle","make":"Test","model":"Test","year":2024,"vin":"TESTV1N0000000483"} """ },
        { "unknown operation", """ "sensitive":{"vin":{"op":"erase"}} """ },
        { "plain text instead of an operation", """ "sensitive":{"vin":"TESTV1N0000000483"} """ },
        { "infinite number", """ "metadata":{"type":"BankAccount","bankAccountType":"Checking","apy":1e400} """ }
    };

    [Theory]
    [MemberData(nameof(MalformedTypeDetails))]
    public async Task Malformed_type_details_are_rejected_before_the_service(string name, string member)
    {
        var body = System.Text.Encoding.UTF8.GetBytes($$"""{"name":"Synthetic","type":"Vehicle","currentValue":1,{{member}}}""");
        var (context, request) = CreatePipelineContext(body, SerializationFactory.JsonContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = (await act.Should().ThrowAsync<ValidationException>(name)).Which;
        rejection.Errors.Should().NotBeEmpty();
        rejection.Message.Should().NotContain(SYNTHETIC_VIN);
        AssertServiceNeverCalled();
    }

    private const string RETIRED = "TEST-0000-4830";

    [Fact]
    public async Task MemoryPack_dates_that_cannot_be_stored_are_rejected()
    {
        var body = Serialize(new CreateAssetRequest
        {
            Name = "Synthetic", Type = AssetType.BankAccount, CurrentValue = 1, PurchaseDate = UnstorableDates.AfterMaxValue,
            Metadata = new BankAccountMetadata { BankAccountType = BankAccountType.Cd, MaturityDate = UnstorableDates.AfterMaxValue }
        }, SerializationFactory.MemoryPackContentType);
        var (context, request) = CreatePipelineContext(body, SerializationFactory.MemoryPackContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        var rejection = (await act.Should().ThrowAsync<ValidationException>()).Which;
        rejection.Errors!.Keys.Should().BeEquivalentTo("PurchaseDate", "Metadata.MaturityDate");
        AssertServiceNeverCalled();
    }

    [Theory]
    [InlineData("accountNumber", "AccountNumber", "sensitive.accountNumber")]
    [InlineData("AccountNumber", "AccountNumber", "sensitive.accountNumber")]
    [InlineData("policyNumber", "PolicyNumber", "sensitive.accountNumber")]
    [InlineData("routingNumber", "RoutingNumber", "sensitive.routingNumber")]
    [InlineData("ein", "Ein", "sensitive.ein")]
    [InlineData("vin", "Vin", "sensitive.vin")]
    public async Task Protected_value_outside_the_sensitive_block_is_rejected(string member, string field, string advice) =>
        await AssertUpdateRejectedAsync($$""" "{{member}}":"{{RETIRED}}" """, field, advice);

    [Theory]
    [InlineData(""" "sensitive":{"policyNumber":{"op":"replace","value":"TEST-0000-4830"}} """, "Sensitive")]
    [InlineData(""" "sensitive":{"accountNumber":{"operation":"replace","value":null,"new":"TEST-0000-4830"}} """, "Sensitive.AccountNumber")]
    public async Task Unknown_member_of_the_sensitive_block_is_rejected(string member, string field) =>
        await AssertUpdateRejectedAsync(member, field, "accepts only");

    private async Task AssertUpdateRejectedAsync(string member, string field, string advice)
    {
        var body = System.Text.Encoding.UTF8.GetBytes($$"""{"name":"Synthetic","type":"BankAccount","currentValue":1,{{member}}}""");
        var (context, request) = CreatePipelineContext(body, SerializationFactory.JsonContentType);

        var act = () => RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        var rejection = (await act.Should().ThrowAsync<ValidationException>()).Which;
        rejection.Errors!.Keys.Should().Equal(field);
        rejection.Message.Should().Contain(advice);
        rejection.ToString().Should().NotContain(RETIRED);
        AssertServiceNeverCalled();
    }

    [Fact]
    public async Task Response_can_be_sent_back_as_an_update()
    {
        assetService.Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION)).ReturnsAsync(SyntheticAssetDto("Synthetic"));
        var response = SyntheticAssetDto("Synthetic") with
        {
            Sensitive = new AssetSensitiveDto { AccountNumber = new SensitiveValueDto { HasValue = true, Masked = "••••4830" } }
        };
        var body = await Serialization.SerializeAsync(response, SerializationFactory.JsonContentType);
        var (context, request) = CreatePipelineContext(body, SerializationFactory.JsonContentType);

        await RunPipelineAsync(context, (sut, ctx) => sut.UpdateAsset(request, ctx, TestAssetId.ToString()));

        assetService.Verify(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.Is<UpdateAssetRequest>(
            r => r.Sensitive!.AccountNumber!.Op == SensitiveFieldOperation.Keep), VERSION), Times.Once);
    }

    [Fact]
    public async Task Discriminator_may_follow_the_other_members()
    {
        assetService.Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>())).ReturnsAsync(SyntheticAssetDto("Synthetic"));
        var body = """{"name":"Synthetic","type":"Vehicle","currentValue":1,"metadata":{"make":"Test","model":"Test","year":2024,"type":"Vehicle"}}"""u8.ToArray();
        var (context, request) = CreatePipelineContext(body, SerializationFactory.JsonContentType);

        await RunPipelineAsync(context, (sut, ctx) => sut.CreateAsset(request, ctx));

        assetService.Verify(s => s.CreateAssetAsync(
            TestUserId, It.Is<CreateAssetRequest>(r => ((VehicleMetadata)r.Metadata!).Year == 2024)), Times.Once);
    }

    // =========================================================================
    // Pipeline helpers
    // =========================================================================

    /// <summary>
    ///     Asserts the pipeline ran the registered validator exactly once, on a request equal to
    ///     <paramref name="expected"/>, and that it passed. Returns the instance that was validated.
    /// </summary>
    private T AssertRegisteredValidatorAccepted<T>(T expected)
    {
        var recorded = validations.Should().ContainSingle("the registered validator must run exactly once").Subject;
        recorded.Result.IsValid.Should().BeTrue();
        return recorded.Request.Should().BeOfType<T>().Which.Should().Be(expected).And.Subject.As<T>();
    }

    /// <summary>
    ///     Asserts the pipeline ran the registered validator exactly once, on a request equal to
    ///     <paramref name="request"/>, that the validator reported exactly <paramref name="expectedErrors"/>
    ///     (field names and messages, in order), and that the rejection carries those same errors with the
    ///     validator's first message as the exception message (never the generic missing-body message).
    /// </summary>
    private void AssertRejectedByRegisteredValidator<T>(
        ValidationException rejection, T request, IReadOnlyDictionary<string, string[]> expectedErrors)
    {
        var recorded = validations.Should().ContainSingle("the registered validator must run exactly once").Subject;
        recorded.Request.Should().BeOfType<T>().Which.Should().Be(request);
        var reported = recorded.Result.Errors
            .GroupBy(error => error.PropertyName)
            .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray());
        reported.Should().BeEquivalentTo(expectedErrors, options => options.WithStrictOrdering(),
            "the fixture must break exactly the intended rules, each with its own message");

        rejection.Message.Should().Be(recorded.Result.Errors[0].ErrorMessage).And.NotBe(BODY_REQUIRED_MESSAGE);
        rejection.Errors.Should().NotBeNull();
        rejection.Errors!.Keys.Should().BeEquivalentTo(expectedErrors.Keys);
        foreach (var (field, messages) in rejection.Errors)
        {
            messages.Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Equal(expectedErrors[field]);
        }
    }

    private void AssertServiceNeverCalled() =>
        assetService.Invocations.Should().BeEmpty("rejected input must never reach any asset service method");

    private static void AssertUtcDates(params DateTime?[] dates) =>
        dates.Should().AllSatisfy(date => date.Should().NotBeNull().And.Subject!.Value.Kind.Should().Be(DateTimeKind.Utc));

    private (TestFunctionContext Context, HttpRequestData Request) CreatePipelineContext(byte[] body, string contentType)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISerializationFactory>(Serialization);
        services.AddApplicationValidators();
        RecordRegisteredValidator<CreateAssetRequest>(services);
        RecordRegisteredValidator<UpdateAssetRequest>(services);

        // Like the Functions host, resolve the invocation's services from a scope, with scope validation on.
        rootServices = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        invocationScope = rootServices.CreateScope();

        var context = new TestFunctionContext { FunctionDefinitionValue = new StubFunctionDefinition() }
            .WithAuthentication(TestUserId)
            .WithServices(invocationScope.ServiceProvider);

        var request = context.CreateMockHttpRequest();
        request.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection
        {
            { HttpHeaderNames.ContentType, contentType },
            { HttpHeaderNames.IfMatch, $"\"{VERSION}\"" }
        });
        requestBody = new MemoryStream(body);
        request.SetupGet(r => r.Body).Returns(requestBody);

        return (context, request.Object);
    }

    /// <summary>
    ///     Wraps each existing <see cref="IValidator{T}"/> registration so the pipeline still resolves the
    ///     production validator, and every validation it performs is recorded for the test. A type with no
    ///     registration stays unregistered.
    /// </summary>
    private void RecordRegisteredValidator<T>(IServiceCollection services)
    {
        foreach (var registration in services.Where(d => d.ServiceType == typeof(IValidator<T>) && !d.IsKeyedService).ToList())
        {
            services.Remove(registration);
            services.Add(new ServiceDescriptor(
                typeof(IValidator<T>),
                provider => new RecordingValidator<T>((IValidator<T>)CreateRegisteredInstance(provider, registration), validations),
                registration.Lifetime));
        }
    }

    private static object CreateRegisteredInstance(IServiceProvider provider, ServiceDescriptor registration) =>
        registration.ImplementationInstance
        ?? registration.ImplementationFactory?.Invoke(provider)
        ?? ActivatorUtilities.CreateInstance(provider, registration.ImplementationType!);

    private async Task RunPipelineAsync(
        FunctionContext context,
        Func<AssetFunctions, FunctionContext, Task<HttpResponseData>> function)
    {
        var sut = new AssetFunctions(assetService.Object, Serialization, NullLogger<AssetFunctions>.Instance);
        HttpResponseData? response = null;
        var contentNegotiation = new ContentNegotiationMiddleware(
            NullLogger<ContentNegotiationMiddleware>.Instance, Serialization);
        var validation = new ValidationMiddleware(NullLogger<ValidationMiddleware>.Instance);

        await contentNegotiation.Invoke(
            context,
            negotiated => validation.Invoke(negotiated, async validated => response = await function(sut, validated)));

        if (response is null)
        {
            throw new InvalidOperationException("The function did not produce a response.");
        }

        await response.Body.DisposeAsync();
    }

    private static byte[] Serialize<T>(T body, string contentType) =>
        contentType == SerializationFactory.MemoryPackContentType
            ? MemoryPackSerializer.Serialize(body)
            : JsonSerializer.SerializeToUtf8Bytes(body, WireJsonOptions);

    // =========================================================================
    // Synthetic fixtures
    // =========================================================================

    private static CreateAssetRequest FullyPopulatedCreateRequest() => new()
    {
        Name = CREATE_ASSET_NAME,
        Type = AssetType.Vehicle,
        CurrentValue = CREATE_CURRENT_VALUE,
        PurchasePrice = SYNTHETIC_PURCHASE_PRICE,
        PurchaseDate = SyntheticPurchaseDate,
        Description = CREATE_DESCRIPTION,
        Location = CREATE_LOCATION,
        Sensitive = SyntheticSensitiveChanges(CREATE_ACCOUNT_NUMBER),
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
        Name = UPDATE_ASSET_NAME,
        Type = AssetType.Vehicle,
        CurrentValue = UPDATE_CURRENT_VALUE,
        PurchasePrice = SYNTHETIC_PURCHASE_PRICE,
        PurchaseDate = SyntheticPurchaseDate,
        Description = UPDATE_DESCRIPTION,
        Location = UPDATE_LOCATION,
        Sensitive = SyntheticSensitiveChanges(UPDATE_ACCOUNT_NUMBER),
        InstitutionName = SYNTHETIC_INSTITUTION_NAME,
        DepreciationMethod = DepreciationMethod.DecliningBalance,
        SalvageValue = UPDATE_SALVAGE_VALUE,
        UsefulLifeMonths = UPDATE_USEFUL_LIFE_MONTHS,
        InServiceDate = SyntheticInServiceDate,
        MarketValue = UPDATE_MARKET_VALUE,
        LastValuationDate = UpdateValuationDate,
        Metadata = SyntheticVehicleMetadata()
    };

    private static AssetSensitiveChanges SyntheticSensitiveChanges(string accountNumber) => new()
    {
        AccountNumber = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = accountNumber },
        Vin = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = SYNTHETIC_VIN }
    };

    private static VehicleMetadata SyntheticVehicleMetadata() => new()
    {
        Make = SYNTHETIC_VEHICLE_MAKE,
        Model = SYNTHETIC_VEHICLE_MODEL,
        Year = SYNTHETIC_VEHICLE_YEAR,
        Mileage = SYNTHETIC_VEHICLE_MILEAGE,
        Color = SYNTHETIC_VEHICLE_COLOR,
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
        Version = VERSION,
        CreatedAt = SyntheticCreatedAt
    };

    private sealed record RecordedValidation(object Request, ValidationResult Result);

    /// <summary>Forwards to the registered validator and records each request it validated and the result.</summary>
    private sealed class RecordingValidator<T>(IValidator<T> inner, List<RecordedValidation> validations) : IValidator<T>
    {
        public ValidationResult Validate(T instance) => Record(instance!, inner.Validate(instance));

        public async Task<ValidationResult> ValidateAsync(T instance, CancellationToken cancellation = default) =>
            Record(instance!, await inner.ValidateAsync(instance, cancellation));

        public ValidationResult Validate(IValidationContext context) =>
            Record(context.InstanceToValidate, inner.Validate(context));

        public async Task<ValidationResult> ValidateAsync(IValidationContext context, CancellationToken cancellation = default) =>
            Record(context.InstanceToValidate, await inner.ValidateAsync(context, cancellation));

        public IValidatorDescriptor CreateDescriptor() => inner.CreateDescriptor();

        public bool CanValidateInstancesOfType(Type type) => inner.CanValidateInstancesOfType(type);

        private ValidationResult Record(object request, ValidationResult result)
        {
            validations.Add(new RecordedValidation(request, result));
            return result;
        }
    }

    private sealed class StubFunctionDefinition : FunctionDefinition
    {
        public override string PathToAssembly => string.Empty;
        public override string EntryPoint => string.Empty;
        public override string Id => Name;
        public override string Name => nameof(AssetMemoryPackValidationPipelineTests);
        public override IImmutableDictionary<string, BindingMetadata> InputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override IImmutableDictionary<string, BindingMetadata> OutputBindings { get; } =
            ImmutableDictionary<string, BindingMetadata>.Empty;
        public override ImmutableArray<FunctionParameter> Parameters { get; } =
            ImmutableArray<FunctionParameter>.Empty;
    }
}
