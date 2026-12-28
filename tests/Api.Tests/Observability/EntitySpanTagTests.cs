using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Functions.Entities;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using static RajFinancial.Api.Tests.Middleware.ExceptionMiddlewareTestHost;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
///     AB#1325: an entity's slug is made from its name, so spans carry the entity's ID and type and
///     never the slug.
/// </summary>
public sealed class EntitySpanTagTests : IDisposable
{
    private const string SLUG = "qzmk-holdings";

    private readonly TelemetryTestScope scope = new();
    private readonly List<Activity> spans = [];
    private readonly ActivityListener listener;
    private readonly Guid userId = Guid.NewGuid();

    public EntitySpanTagTests()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ObservabilityDomains.Entities,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                scope.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (scope.IsCurrent)
                    spans.Add(activity);
            },
        };
        ActivitySource.AddActivityListener(listener);
    }

    public void Dispose() => listener.Dispose();

    [Fact]
    public async Task Service_spans_carry_the_entity_ID_and_type_and_not_the_slug()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var database = new ApplicationDbContext(options);
        var authorization = new Mock<IAuthorizationService>();
        authorization
            .Setup(a => a.CheckAccessAsync(userId, userId, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));
        var service = new Api.Services.EntityService.EntityService(database, authorization.Object,
            Mock.Of<IContactResolver>(), new EntitySensitiveValues(new UnencryptedSensitiveValueProtector()),
            Mock.Of<ILogger<Api.Services.EntityService.EntityService>>());

        var personal = await service.EnsurePersonalEntityAsync(userId);
        await service.EnsurePersonalEntityAsync(userId);
        var created = await service.CreateEntityAsync(userId,
            new CreateEntityRequest { Name = "qzmk Holdings", Slug = SLUG, Type = EntityType.Business });
        await service.GetEntityByIdAsync(userId, created.Id);
        await service.UpdateEntityAsync(userId, created.Id, new UpdateEntityRequest { Name = "qzmk Holdings" }, database.EntityVersion(created.Id));
        await service.GetRolesAsync(userId, created.Id);
        var role = await service.AssignRoleAsync(userId, created.Id,
            new CreateEntityRoleRequest { ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Officer });
        await service.RemoveRoleAsync(userId, created.Id, role.Id);
        await service.DeleteEntityAsync(userId, created.Id, database.EntityVersion(created.Id));

        AssertTags(9, SLUG, personal.Slug);
    }

    [Fact]
    public async Task Function_spans_carry_the_entity_ID_and_type_and_not_the_slug()
    {
        var entityId = Guid.NewGuid();
        var entities = new Mock<IEntityService>();
        entities.Setup(s => s.GetEntityByIdAsync(userId, entityId))
            .ReturnsAsync(new EntityDetailDto
            {
                Id = entityId, Slug = SLUG, Type = EntityType.Business, Name = "qzmk", IsActive = true,
                CreatedAt = DateTime.UtcNow, ChildEntityCount = 0, Version = "",
            });
        var entity = new EntityDto { Id = entityId, Slug = SLUG, Type = EntityType.Business, Name = "qzmk", IsActive = true, CreatedAt = DateTime.UtcNow, Version = "" };
        entities.Setup(s => s.CreateEntityAsync(userId, It.IsAny<CreateEntityRequest>())).ReturnsAsync(entity);
        entities.Setup(s => s.UpdateEntityAsync(userId, entityId, It.IsAny<UpdateEntityRequest>(), It.IsAny<string>()))
            .ReturnsAsync(entity);
        var functions = new EntityFunctions(entities.Object, CreateMemoryPackNegotiatingFactory(),
            Mock.Of<ILogger<EntityFunctions>>());

        var get = new TestFunctionContext().WithAuthentication(userId);
        await functions.GetEntityById(get.CreateMockHttpRequest().Object, get, entityId.ToString());
        var create = new TestFunctionContext().WithAuthentication(userId)
            .WithRequestBody(new CreateEntityRequest { Name = "qzmk Holdings" });
        await functions.CreateEntity(create.CreateMockHttpRequest().Object, create);
        var update = new TestFunctionContext().WithAuthentication(userId)
            .WithRequestBody(new UpdateEntityRequest { Name = "qzmk Holdings" });
        var change = update.CreateMockHttpRequest();
        change.Object.Headers.TryAddWithoutValidation("If-Match", "\"00000000000007d1\"");
        await functions.UpdateEntity(change.Object, update, entityId.ToString());

        AssertTags(3, SLUG);
    }

    private void AssertTags(int count, params string[] slugs)
    {
        spans.Should().HaveCount(count);
        foreach (var span in spans)
        {
            var tags = span.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value?.ToString());
            tags.Keys.Should().Contain(["entity.id", "entity.type"], "{0} names one entity", span.OperationName);
            tags.Values.Should().NotContain(slugs, "{0} may not carry a slug", span.OperationName);
        }
    }
}
