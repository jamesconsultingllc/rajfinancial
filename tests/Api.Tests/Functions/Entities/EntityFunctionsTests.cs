using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Functions.Entities;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Tests.Functions.Entities;

/// <summary>
/// Tests for <see cref="EntityFunctions"/> route-id validation: an invalid id is rejected with a
/// fixed message that never echoes the URL-decoded route value (SEC-004).
/// </summary>
public class EntityFunctionsTests
{
    private const string INVALID_ENTITY_ID_MESSAGE = "Invalid entity ID format.";
    private const string INVALID_ROLE_ID_MESSAGE = "Invalid role ID format.";

    /// <summary>A URL-decoded route value carrying CR/LF, as an attacker could send it.</summary>
    private const string INJECTED_ID = "not-a-guid\r\nX-Injected: 1";

    private static readonly Guid TestUserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid TestEntityId = Guid.Parse("eeee0000-0000-0000-0000-000000000005");

    private readonly Mock<IEntityService> entityService = new();
    private readonly Mock<ILogger<EntityFunctions>> logger = new();
    private readonly EntityFunctions sut;

    public EntityFunctionsTests() =>
        sut = new EntityFunctions(
            entityService.Object,
            new Mock<ISerializationFactory>().Object,
            logger.Object);

    private static TestFunctionContext CreateAuthenticatedContext() =>
        new TestFunctionContext().WithAuthentication(TestUserId);

    [Fact]
    public async Task GetEntityById_WithInvalidId_ThrowsFixedValidationMessage()
    {
        var context = CreateAuthenticatedContext();
        var request = context.CreateMockHttpRequest();

        var act = () => sut.GetEntityById(request.Object, context, INJECTED_ID);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Message.Should().Be(INVALID_ENTITY_ID_MESSAGE);
        entityService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateEntity_LogsTheTypeAndUserAndNotTheName()
    {
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        entityService.Setup(s => s.CreateEntityAsync(TestUserId, It.IsAny<CreateEntityRequest>()))
            .ThrowsAsync(new InvalidOperationException("stop after the request is logged"));
        var context = CreateAuthenticatedContext()
            .WithRequestBody(new CreateEntityRequest { Name = "qzmk Holdings", Type = EntityType.Business });
        var request = context.CreateMockHttpRequest();

        var act = () => sut.CreateEntity(request.Object, context);

        await act.Should().ThrowAsync<InvalidOperationException>();
        var logged = logger.Invocations.Where(i => i.Method.Name == nameof(ILogger.Log))
            .Select(i => i.Arguments[2]!.ToString()).ToList();
        logged.Should().NotContain(line => line!.Contains("qzmk"));
        logged.Should().Contain($"Creating Business entity for user {TestUserId}");
    }

    [Fact]
    public async Task DeleteEntity_WithInvalidId_ThrowsFixedValidationMessage()
    {
        var context = CreateAuthenticatedContext();
        var request = context.CreateMockHttpRequest();

        var act = () => sut.DeleteEntity(request.Object, context, INJECTED_ID);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Message.Should().Be(INVALID_ENTITY_ID_MESSAGE);
    }

    [Fact]
    public async Task RemoveEntityRole_WithInvalidRoleId_ThrowsFixedValidationMessage()
    {
        var context = CreateAuthenticatedContext();
        var request = context.CreateMockHttpRequest();

        var act = () => sut.RemoveEntityRole(request.Object, context, TestEntityId.ToString(), INJECTED_ID);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Message.Should().Be(INVALID_ROLE_ID_MESSAGE);
        entityService.VerifyNoOtherCalls();
    }
}
