using System.Net;
using AwesomeAssertions;
using FluentValidation;
using MemoryPack;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Functions.Assets;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;
using ValidationException = RajFinancial.Api.Middleware.ValidationException;

namespace RajFinancial.Api.Tests.Functions.Assets;

public sealed class AssetDisposalFunctionsTests
{
    private const string VERSION = "00000000000007d1";
    private const string NEW_VERSION = "00000000000007d2";
    private const string ENTITY_TAG = "\"00000000000007d1\"";

    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid AssetId = Guid.NewGuid();

    private static readonly DisposeAssetRequest Request = new()
    {
        DisposalDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), DisposalPrice = 10.5, DisposalNotes = "Sample"
    };

    private static readonly AssetDetailDto Asset = new()
    {
        Id = AssetId, Name = "Sample", Type = AssetType.Other, CurrentValue = 1, IsDepreciable = false, IsDisposed = true,
        HasBeneficiaries = false, Version = NEW_VERSION, CreatedAt = DateTime.UtcNow
    };

    private readonly Mock<IAssetDisposalService> service = new();
    private readonly Mock<ISerializationFactory> serialization = new();
    private readonly AssetDisposalFunctions sut;

    public AssetDisposalFunctionsTests()
    {
        serialization.Setup(f => f.SerializeAsync(It.IsAny<object>(), It.IsAny<string>())).ReturnsAsync("{}"u8.ToArray());
        sut = new AssetDisposalFunctions(service.Object, serialization.Object, NullLogger<AssetDisposalFunctions>.Instance);
    }

    [Fact]
    public async Task Both_changes_return_the_asset_with_its_new_version()
    {
        service.Setup(s => s.DisposeAsync(UserId, AssetId, Request, VERSION)).ReturnsAsync(Asset);
        service.Setup(s => s.RestoreAsync(UserId, AssetId, VERSION)).ReturnsAsync(Asset);
        var context = NewContext().WithRequestBody(Request);
        context.WithResponseContentType();

        foreach (var change in Changes(NewRequest(context, ENTITY_TAG), context))
        {
            var response = await change();
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.GetValues("ETag").Should().Equal($"\"{NEW_VERSION}\"");
        }

        service.VerifyAll();
        serialization.Verify(f => f.SerializeAsync(Asset, It.IsAny<string>()), Times.Exactly(2));
    }

    [Fact]
    public async Task A_change_without_a_usable_version_does_not_reach_the_service()
    {
        var context = NewContext().WithRequestBody(new DisposeAssetRequest());

        foreach (var change in Changes(NewRequest(context), context))
            (await change.Should().ThrowAsync<PreconditionException>()).Which.IsMissing.Should().BeTrue();
        foreach (var change in Changes(NewRequest(context, "*"), context))
            (await change.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionInvalid);

        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task An_unknown_caller_and_a_malformed_ID_are_refused()
    {
        var anonymous = new TestFunctionContext();
        foreach (var change in Changes(NewRequest(anonymous, ENTITY_TAG), anonymous))
            await change.Should().ThrowAsync<UnauthorizedException>();

        var context = NewContext();
        foreach (var change in Changes(NewRequest(context, ENTITY_TAG), context, "not-a-guid\r\nX-Injected: 1"))
            await change.Should().ThrowAsync<ValidationException>().WithMessage("Invalid asset ID format.");

        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_registered_validator_checks_the_body()
    {
        await using var provider = new ServiceCollection().AddApplicationValidators().BuildServiceProvider();
        provider.GetService<IValidator<DisposeAssetRequest>>().Should().NotBeNull();
        var context = NewContext().WithServices(provider).WithRequestBody(new DisposeAssetRequest { DisposalPrice = -1 });

        var dispose = () => sut.DisposeAsset(NewRequest(context, ENTITY_TAG), context, AssetId.ToString());

        (await dispose.Should().ThrowAsync<ValidationException>()).Which.Errors!.Keys
            .Should().BeEquivalentTo(nameof(DisposeAssetRequest.DisposalDate), nameof(DisposeAssetRequest.DisposalPrice));
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public void The_request_survives_the_binary_format() =>
        MemoryPackSerializer.Deserialize<DisposeAssetRequest>(MemoryPackSerializer.Serialize(Request)).Should().Be(Request);

    private Func<Task<HttpResponseData>>[] Changes(HttpRequestData request, TestFunctionContext context, string? id = null) =>
    [
        () => sut.DisposeAsset(request, context, id ?? AssetId.ToString()),
        () => sut.RestoreAsset(request, context, id ?? AssetId.ToString())
    ];

    private static TestFunctionContext NewContext() => new TestFunctionContext().WithAuthentication(UserId);

    private static HttpRequestData NewRequest(TestFunctionContext context, params string[] ifMatch)
    {
        var request = context.CreateMockHttpRequest();
        if (ifMatch.Length > 0)
            request.Object.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return request.Object;
    }
}
