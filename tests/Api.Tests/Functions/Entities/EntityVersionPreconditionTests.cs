using System.Net;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Functions.Entities;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.EntityService;
using ValidationException = RajFinancial.Api.Middleware.ValidationException;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Tests.Functions.Entities;

/// <summary>The <c>If-Match</c> rules of the entity endpoints.</summary>
public class EntityVersionPreconditionTests
{
    private const string VERSION = "00000000000007d1";

    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid EntityId = Guid.NewGuid();

    private readonly Mock<IEntityService> service = new(MockBehavior.Strict);
    private readonly EntityFunctions sut;

    public EntityVersionPreconditionTests() =>
        sut = new EntityFunctions(service.Object, Mock.Of<ISerializationFactory>(), NullLogger<EntityFunctions>.Instance);

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task A_change_without_a_version_is_refused_before_anything_is_read(string method)
    {
        var act = () => ChangeAsync(method, ifMatch: null);

        var refusal = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        refusal.IsMissing.Should().BeTrue();
        refusal.ErrorCode.Should().Be(EntityErrorCodes.VersionRequired);
        service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("PUT", "*")]
    [InlineData("PUT", "00000000000007d1")]
    [InlineData("PUT", "W/\"00000000000007d1\"")]
    [InlineData("DELETE", "\"00000000000007d1\", \"00000000000007d2\"")]
    [InlineData("DELETE", "\"short\"")]
    public async Task A_malformed_version_is_refused(string method, string ifMatch)
    {
        var act = () => ChangeAsync(method, ifMatch);

        (await act.Should().ThrowAsync<ValidationException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.VersionInvalid);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_delete_passes_the_version_on()
    {
        service.Setup(s => s.DeleteEntityAsync(UserId, EntityId, VERSION)).Returns(Task.CompletedTask);

        var response = await ChangeAsync("DELETE", $"\"{VERSION}\"");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        service.VerifyAll();
    }

    private Task<HttpResponseData> ChangeAsync(string method, string? ifMatch)
    {
        var context = new TestFunctionContext().WithAuthentication(UserId)
            .WithRequestBody(new UpdateEntityRequest { Name = "Sample" });
        var request = context.CreateMockHttpRequest();
        if (ifMatch is not null)
            request.Object.Headers.TryAddWithoutValidation("If-Match", ifMatch);

        return method == "PUT"
            ? sut.UpdateEntity(request.Object, context, EntityId.ToString())
            : sut.DeleteEntity(request.Object, context, EntityId.ToString());
    }
}
