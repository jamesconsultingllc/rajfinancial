// ============================================================================
// RAJ Financial - AssetFunctions Unit Tests
// ============================================================================
// Tests the Azure Functions HTTP layer in isolation. The service layer
// (EF Core + authorization) is tested separately in AssetServiceTests.
// These tests verify:
//   - Parameter parsing (query strings, route params)
//   - Proper delegation to IAssetService
//   - HTTP status codes (200, 201, 204, 401)
//   - Error handling (invalid GUID → ValidationException, missing resource → NotFoundException)
// ============================================================================

using System.Collections.Specialized;
using System.Net;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Functions.Assets;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Functions.Assets;

/// <summary>
///     Unit tests for <see cref="AssetFunctions"/>.
///     Verifies HTTP layer behavior: routing, status codes, delegation to service.
/// </summary>
public class AssetFunctionsTests
{
    private const string OTHER_USER_ID = "cccc0000-0000-0000-0000-000000000003";
    private const string VERSION = "00000000000007d1";
    private const string ENTITY_TAG = "\"00000000000007d1\"";
    private const string INVALID_ASSET_ID_MESSAGE = "Invalid asset ID format.";

    /// <summary>A URL-decoded route value carrying CR/LF, as an attacker could send it.</summary>
    private const string INJECTED_ID = "not-a-guid\r\nX-Injected: 1";

    private static readonly Guid TestUserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid TestAssetId = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");

    private readonly Mock<IAssetService> assetServiceMock = new();
    private readonly Mock<ISerializationFactory> serializationFactoryMock = new();
    private readonly Mock<ILogger<AssetFunctions>> loggerMock = new();
    private readonly AssetFunctions sut;

    public AssetFunctionsTests()
    {
        sut = new AssetFunctions(
            assetServiceMock.Object,
            serializationFactoryMock.Object,
            loggerMock.Object);
    }

    // =========================================================================
    // GetAssets
    // =========================================================================

    public static TheoryData<string, string, AssetListQuery> ListQueries => new()
    {
        { "ownerUserId", OTHER_USER_ID, new AssetListQuery() },
        { "OWNERUSERID", OTHER_USER_ID, new AssetListQuery() },
        { "type", "Vehicle", new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle) } },
        { "type", "vehicle", new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle) } },
        { "type", "1", new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle) } },
        { "type", "Vehicle,Other", new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle, AssetType.Other) } },
        // The same types in another order, or given twice, are the same filter.
        { "type", "Other,vehicle,1,99", new AssetListQuery { Types = AssetTypeFilter.Of(AssetType.Vehicle, AssetType.Other) } },
        {
            "type", string.Join(',', Enum.GetNames<AssetType>()),
            new AssetListQuery { Types = AssetTypeFilter.Of(Enum.GetValues<AssetType>()) }
        },
        { "disposed", "false", new AssetListQuery() },
        { "disposed", "true", new AssetListQuery { Disposed = AssetDisposedFilter.Disposed } },
        { "disposed", "all", new AssetListQuery { Disposed = AssetDisposedFilter.All } },
        { "sort", "name", new AssetListQuery() },
        { "sort", "-name", new AssetListQuery { Descending = true } },
        { "sort", "value", new AssetListQuery { SortBy = AssetSortBy.CurrentValue } },
        { "sort", "-value", new AssetListQuery { SortBy = AssetSortBy.CurrentValue, Descending = true } },
        { "sort", "purchaseDate", new AssetListQuery { SortBy = AssetSortBy.PurchaseDate } },
        { "sort", "-purchaseDate", new AssetListQuery { SortBy = AssetSortBy.PurchaseDate, Descending = true } },
        { "limit", "1", new AssetListQuery { Limit = 1 } },
        { "limit", "200", new AssetListQuery { Limit = 200 } },
        { "cursor", "opaque", new AssetListQuery { Cursor = "opaque" } }
    };

    [Theory]
    [MemberData(nameof(ListQueries))]
    public async Task GetAssets_ReadsEveryQueryParameter(string name, string value, AssetListQuery expected)
    {
        var ownerId = value == OTHER_USER_ID ? Guid.Parse(OTHER_USER_ID) : TestUserId;
        await ShouldListAsync(new NameValueCollection { { name, value } }, ownerId, expected);
    }

    [Fact]
    public Task GetAssets_WithoutParameters_ListsTheFirst50ActiveAssetsOfTheCaller() =>
        ShouldListAsync([], TestUserId, new AssetListQuery
        {
            Types = AssetTypeFilter.All, Disposed = AssetDisposedFilter.Active, Descending = false, Limit = 50, Cursor = null
        });

    [Fact]
    public Task GetAssets_ReadsParametersTogether() =>
        ShouldListAsync(
            new NameValueCollection
            {
                { "ownerUserId", OTHER_USER_ID }, { "type", "RealEstate" }, { "disposed", "all" },
                { "sort", "-name" }, { "limit", "25" }, { "cursor", "opaque" }
            },
            Guid.Parse(OTHER_USER_ID),
            new AssetListQuery
            {
                Types = AssetTypeFilter.Of(AssetType.RealEstate), Disposed = AssetDisposedFilter.All, Descending = true, Limit = 25, Cursor = "opaque"
            });

    private async Task ShouldListAsync(NameValueCollection query, Guid ownerId, AssetListQuery expected)
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, query);
        var page = new AssetPageDto { Items = [CreateAssetDto()], NextCursor = "next" };
        assetServiceMock.Setup(s => s.GetAssetsAsync(TestUserId, ownerId, expected)).ReturnsAsync(page);
        SetupSerializationResponse(context);

        await sut.GetAssets(req.Object, context);

        assetServiceMock.Verify(s => s.GetAssetsAsync(TestUserId, ownerId, expected), Times.Once);
        serializationFactoryMock.Verify(f => f.SerializeAsync(page, It.IsAny<string>()), Times.Once);
    }

    [Theory]
    [InlineData("includeDisposed", "true", AssetErrorCodes.QueryParameterUnknown)]
    [InlineData("unknown-typed-by-the-user", "typed", AssetErrorCodes.QueryParameterUnknown)]
    [InlineData(null, "typed", AssetErrorCodes.QueryParameterUnknown)]
    [InlineData("ownerUserId", "typed", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "typed", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "999", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "+1", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "Vehicle,typed", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "Vehicle,", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", ",", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "Vehicle, Other", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("type", "Vehicle;Other", AssetErrorCodes.QueryValueInvalid)]
    // One more value than there are types, although each is known.
    [InlineData("type", "1,1,1,1,1,1,1,1,1,1,1,1,1", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("disposed", "typed", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("disposed", "ALL", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("sort", "currentValue", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("limit", "0", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("limit", "201", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("limit", "-1", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("limit", " 10", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("limit", "99999999999", AssetErrorCodes.QueryValueInvalid)]
    [InlineData("cursor", "", AssetErrorCodes.QueryValueInvalid)]
    public async Task GetAssets_RefusesWhatItDoesNotSupport(string? name, string value, string code)
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, new NameValueCollection { { name, value } });

        var act = () => sut.GetAssets(req.Object, context);

        var rejection = (await act.Should().ThrowAsync<ValidationException>()).Which;
        rejection.ErrorCode.Should().Be(code);
        rejection.Errors!.Keys.Should().Equal(code == AssetErrorCodes.QueryValueInvalid ? name! : "query");
        rejection.Message.Should().NotContain("typed");
        assetServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetAssets_RefusesARepeatedParameter()
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, new NameValueCollection { { "limit", "10" }, { "limit", "20" } });

        var act = () => sut.GetAssets(req.Object, context);

        (await act.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.QueryValueInvalid);
    }

    // =========================================================================
    // GetAssetSummary
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAssetSummary_ReturnsTheSummaryOfTheOwner(bool ofAnotherUser)
    {
        var ownerId = ofAnotherUser ? Guid.Parse(OTHER_USER_ID) : TestUserId;
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, ofAnotherUser ? new NameValueCollection { { "ownerUserId", OTHER_USER_ID } } : []);
        var summary = new PortfolioSummaryDto { TotalValue = 1, TotalAssets = 1, DisposedAssets = 0, ByType = [] };
        assetServiceMock.Setup(s => s.GetSummaryAsync(TestUserId, ownerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);
        SetupSerializationResponse(context);

        await sut.GetAssetSummary(req.Object, context);

        serializationFactoryMock.Verify(f => f.SerializeAsync(summary, It.IsAny<string>()), Times.Once);
    }

    [Theory]
    [InlineData("type", "Vehicle", AssetErrorCodes.QueryParameterUnknown)]
    [InlineData("ownerUserId", "typed", AssetErrorCodes.QueryValueInvalid)]
    public async Task GetAssetSummary_RefusesWhatItDoesNotSupport(string name, string value, string code)
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, new NameValueCollection { { name, value } });

        var act = () => sut.GetAssetSummary(req.Object, context);

        (await act.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(code);
        assetServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetAssetSummary_Unauthenticated_ThrowsUnauthorized()
    {
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        var act = () => sut.GetAssetSummary(req.Object, context);

        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    [Fact]
    public async Task GetAssets_Unauthenticated_ThrowsUnauthorized()
    {
        // Arrange
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.GetAssets(req.Object, context);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    // =========================================================================
    // GetAssetById
    // =========================================================================

    [Fact]
    public async Task GetAssetById_ValidId_DelegatesToService()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);
        var detail = CreateAssetDetailDto();

        assetServiceMock
            .Setup(s => s.GetAssetByIdAsync(TestUserId, TestAssetId))
            .ReturnsAsync(detail);

        SetupSerializationResponse(context);

        // Act
        await sut.GetAssetById(req.Object, context, TestAssetId.ToString());

        // Assert
        assetServiceMock.Verify(
            s => s.GetAssetByIdAsync(TestUserId, TestAssetId),
            Times.Once);
    }

    [Fact]
    public async Task GetAssetById_InvalidGuid_ThrowsValidationException()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.GetAssetById(req.Object, context, INJECTED_ID);

        // Assert
        await act.Should().ThrowAsync<ValidationException>()
            .WithMessage(INVALID_ASSET_ID_MESSAGE, "the raw route value is never echoed (SEC-004)");
    }

    [Fact]
    public async Task GetAssetById_NotFound_ThrowsNotFound()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);

        assetServiceMock
            .Setup(s => s.GetAssetByIdAsync(TestUserId, TestAssetId))
            .ReturnsAsync((AssetDetailDto?)null);

        // Act
        var act = () => sut.GetAssetById(req.Object, context, TestAssetId.ToString());

        // Assert
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task GetAssetById_Unauthenticated_ThrowsUnauthorized()
    {
        // Arrange
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.GetAssetById(req.Object, context, TestAssetId.ToString());

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    // =========================================================================
    // CreateAsset
    // =========================================================================

    [Fact]
    public async Task CreateAsset_ValidRequest_DelegatesToService()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var createRequest = new CreateAssetRequest
        {
            Name = "New Asset",
            Type = AssetType.BankAccount,
            CurrentValue = 5000
        };
        context.WithRequestBody(createRequest);

        var req = CreateMockRequest(context);
        var createdDto = CreateAssetDto("New Asset");

        assetServiceMock
            .Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()))
            .ReturnsAsync(createdDto);

        SetupSerializationResponse(context);

        // Act
        await sut.CreateAsset(req.Object, context);

        // Assert
        assetServiceMock.Verify(
            s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateAsset_Unauthenticated_ThrowsUnauthorized()
    {
        // Arrange
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.CreateAsset(req.Object, context);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    // =========================================================================
    // UpdateAsset
    // =========================================================================

    [Fact]
    public async Task UpdateAsset_ValidRequest_DelegatesToService()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var updateRequest = new UpdateAssetRequest
        {
            Name = "Updated Asset",
            Type = AssetType.Investment,
            CurrentValue = 75_000
        };
        context.WithRequestBody(updateRequest);

        var req = CreateMockRequest(context, ifMatch: ENTITY_TAG);
        var updatedDto = CreateAssetDto("Updated Asset");

        assetServiceMock
            .Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION))
            .ReturnsAsync(updatedDto);

        SetupSerializationResponse(context);

        // Act
        await sut.UpdateAsset(req.Object, context, TestAssetId.ToString());

        // Assert
        assetServiceMock.Verify(
            s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION),
            Times.Once);
    }

    [Fact]
    public async Task UpdateAsset_InvalidGuid_ThrowsValidationException()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.UpdateAsset(req.Object, context, INJECTED_ID);

        // Assert
        await act.Should().ThrowAsync<ValidationException>()
            .WithMessage(INVALID_ASSET_ID_MESSAGE, "the raw route value is never echoed (SEC-004)");
    }

    [Fact]
    public async Task UpdateAsset_Unauthenticated_ThrowsUnauthorized()
    {
        // Arrange
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.UpdateAsset(req.Object, context, TestAssetId.ToString());

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    // =========================================================================
    // DeleteAsset
    // =========================================================================

    [Fact]
    public async Task DeleteAsset_ValidId_ReturnsNoContent()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, ifMatch: ENTITY_TAG);

        assetServiceMock
            .Setup(s => s.DeleteAssetAsync(TestUserId, TestAssetId, VERSION))
            .Returns(Task.CompletedTask);

        // Act
        var response = await sut.DeleteAsset(req.Object, context, TestAssetId.ToString());

        // Assert
        assetServiceMock.Verify(
            s => s.DeleteAssetAsync(TestUserId, TestAssetId, VERSION),
            Times.Once);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DeleteAsset_InvalidGuid_ThrowsValidationException()
    {
        // Arrange
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.DeleteAsset(req.Object, context, INJECTED_ID);

        // Assert
        await act.Should().ThrowAsync<ValidationException>()
            .WithMessage(INVALID_ASSET_ID_MESSAGE, "the raw route value is never echoed (SEC-004)");
    }

    [Fact]
    public async Task DeleteAsset_Unauthenticated_ThrowsUnauthorized()
    {
        // Arrange
        var context = CreateUnauthenticatedContext();
        var req = CreateMockRequest(context);

        // Act
        var act = () => sut.DeleteAsset(req.Object, context, TestAssetId.ToString());

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    // =========================================================================
    // Versions
    // =========================================================================

    [Fact]
    public async Task Single_asset_responses_carry_the_version_as_their_entity_tag()
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, ifMatch: ENTITY_TAG);
        SetupSerializationResponse(context);
        assetServiceMock.Setup(s => s.GetAssetByIdAsync(TestUserId, TestAssetId)).ReturnsAsync(CreateAssetDetailDto());
        assetServiceMock.Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>())).ReturnsAsync(CreateAssetDto());
        assetServiceMock.Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION))
            .ReturnsAsync(CreateAssetDto());

        var read = await sut.GetAssetById(req.Object, context, TestAssetId.ToString());
        context.WithRequestBody(new CreateAssetRequest { Name = "Sample", Type = AssetType.Other, CurrentValue = 1 });
        var created = await sut.CreateAsset(req.Object, context);
        context.WithRequestBody(new UpdateAssetRequest { Name = "Sample", Type = AssetType.Other, CurrentValue = 1 });
        var updated = await sut.UpdateAsset(req.Object, context, TestAssetId.ToString());

        foreach (var response in new[] { read, created, updated })
            response.Headers.GetValues("ETag").Should().Equal(ENTITY_TAG);
    }

    [Fact]
    public async Task A_change_without_a_version_is_refused_before_the_service_is_called()
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context);

        foreach (var change in Changes(req.Object, context))
        {
            var refusal = (await change.Should().ThrowAsync<PreconditionException>()).Which;
            refusal.IsMissing.Should().BeTrue();
            refusal.ErrorCode.Should().Be(AssetErrorCodes.VersionRequired);
        }

        assetServiceMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("*")]
    [InlineData("not-a-version")]
    [InlineData("W/\"00000000000007d1\"")]
    [InlineData(ENTITY_TAG, "\"00000000000007d2\"")]
    public async Task A_change_with_a_malformed_version_is_refused_without_repeating_it(params string[] ifMatch)
    {
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, ifMatch: ifMatch);

        foreach (var change in Changes(req.Object, context))
        {
            var refusal = (await change.Should().ThrowAsync<ValidationException>()).Which;
            refusal.ErrorCode.Should().Be(AssetErrorCodes.VersionInvalid);
            refusal.Message.Should().NotContain(ifMatch[0]);
        }

        assetServiceMock.VerifyNoOtherCalls();
    }

    private Func<Task>[] Changes(HttpRequestData request, TestFunctionContext context) =>
    [
        () => sut.UpdateAsset(request, context, TestAssetId.ToString()),
        () => sut.DeleteAsset(request, context, TestAssetId.ToString())
    ];

    // =========================================================================
    // Logging
    // =========================================================================

    [Fact]
    public async Task Logs_never_contain_what_the_user_typed()
    {
        const string typed = "TypedByTheUser";
        var context = CreateAuthenticatedContext();
        var req = CreateMockRequest(context, ifMatch: ENTITY_TAG);
        SetupSerializationResponse(context);
        var dto = CreateAssetDto(typed);
        assetServiceMock.Setup(s => s.GetAssetByIdAsync(TestUserId, TestAssetId))
            .ReturnsAsync(CreateAssetDetailDto() with { Name = typed });
        assetServiceMock.Setup(s => s.CreateAssetAsync(TestUserId, It.IsAny<CreateAssetRequest>())).ReturnsAsync(dto);
        assetServiceMock.Setup(s => s.UpdateAssetAsync(TestUserId, TestAssetId, It.IsAny<UpdateAssetRequest>(), VERSION)).ReturnsAsync(dto);
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);

        await sut.GetAssetById(req.Object, context, TestAssetId.ToString());
        context.WithRequestBody(new CreateAssetRequest { Name = typed, Type = AssetType.Other, CurrentValue = 1, Description = typed });
        await sut.CreateAsset(req.Object, context);
        context.WithRequestBody(new UpdateAssetRequest { Name = typed, Type = AssetType.Other, CurrentValue = 1, Description = typed });
        await sut.UpdateAsset(req.Object, context, TestAssetId.ToString());

        var states = loggerMock.Invocations
            .Where(i => i.Method.Name == nameof(ILogger.Log))
            .SelectMany(i => ((IReadOnlyList<KeyValuePair<string, object?>>)i.Arguments[2])
                .Select(p => p.Value?.ToString()).Append(i.Arguments[2].ToString()))
            .ToList();
        states.Should().NotBeEmpty();
        states.Should().NotContain(text => text != null && text.Contains(typed));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    /// <summary>
    ///     Creates a <see cref="TestFunctionContext"/> configured as an authenticated user.
    /// </summary>
    private static TestFunctionContext CreateAuthenticatedContext() =>
        new TestFunctionContext().WithAuthentication(TestUserId);

    /// <summary>
    ///     Creates a <see cref="TestFunctionContext"/> with no authentication.
    ///     <c>GetUserIdAsGuid()</c> will return null, triggering <see cref="UnauthorizedException"/>.
    /// </summary>
    private static TestFunctionContext CreateUnauthenticatedContext() => new();

    /// <summary>
    ///     Creates a mock <see cref="HttpRequestData"/> with optional query parameters
    ///     using the context's <see cref="TestFunctionContext.CreateMockHttpRequest"/> builder.
    /// </summary>
    private static Mock<HttpRequestData> CreateMockRequest(
        TestFunctionContext context,
        NameValueCollection? queryParams = null,
        params string[] ifMatch)
    {
        var request = context.CreateMockHttpRequest(queryParams);
        if (ifMatch.Length > 0)
            request.Object.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return request;
    }

    /// <summary>
    ///     Sets up the <c>CreateSerializedResponseAsync</c> extension method dependencies.
    ///     Configures response content type and serialization factory to return valid bytes.
    /// </summary>
    private void SetupSerializationResponse(TestFunctionContext context)
    {
        context.WithResponseContentType();

        // Mock the serialization factory to return valid bytes
        serializationFactoryMock
            .Setup(f => f.SerializeAsync(It.IsAny<object>(), It.IsAny<string>()))
            .ReturnsAsync("{}"u8.ToArray());
    }

    /// <summary>
    ///     Creates a test <see cref="AssetDto"/> with sensible defaults.
    /// </summary>
    private static AssetDto CreateAssetDto(string name = "Test Asset") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Type = AssetType.BankAccount,
        CurrentValue = 5_000d,
        IsDepreciable = false,
        IsDisposed = false,
        HasBeneficiaries = false,
        Version = VERSION,
        CreatedAt = DateTime.UtcNow
    };

    /// <summary>
    ///     Creates a test <see cref="AssetDetailDto"/> with sensible defaults.
    /// </summary>
    private static AssetDetailDto CreateAssetDetailDto() => new()
    {
        Id = TestAssetId,
        Name = "Detail Asset",
        Type = AssetType.BankAccount,
        CurrentValue = 10_000d,
        IsDepreciable = false,
        IsDisposed = false,
        HasBeneficiaries = false,
        Version = VERSION,
        CreatedAt = DateTime.UtcNow
    };
}
