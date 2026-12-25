using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using EntityServiceImpl = RajFinancial.Api.Services.EntityService.EntityService;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Data;

/// <summary>Entity saves that happen at the same time, and the row version migration, on SQL Server.</summary>
public sealed class EntityVersionSqlTests(SqlServerTestDatabase database) : IClassFixture<SqlServerTestDatabase>
{
    private const string BEFORE_ROW_VERSION = "20261224095705_ProtectEntityEin";
    private const string FIRST_EIN = "00-0001111";
    private const string NEW_EIN = "00-0002222";
    private const string OUTDATED_EIN = "00-0003333";

    private readonly Guid ownerId = Guid.NewGuid();

    [SqlServerTheory]
    [InlineData(SensitiveFieldOperation.Keep)]
    [InlineData(SensitiveFieldOperation.Replace)]
    [InlineData(SensitiveFieldOperation.Clear)]
    public async Task An_update_cannot_overwrite_a_change_it_has_not_seen(SensitiveFieldOperation operation)
    {
        var created = await CreateAsync();

        await ShouldLoseTheRaceAsync(created, s => s.UpdateEntityAsync(ownerId, created.Id, Change("Outdated", operation, OUTDATED_EIN), created.Version));
    }

    [SqlServerFact]
    public async Task A_delete_cannot_remove_a_change_it_has_not_seen()
    {
        var created = await CreateAsync();

        await ShouldLoseTheRaceAsync(created, s => s.DeleteEntityAsync(ownerId, created.Id, created.Version));
    }

    [SqlServerFact]
    public async Task Of_two_updates_sent_at_once_one_is_refused()
    {
        var created = await CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
        {
            await using var db = database.NewContext();
            try
            {
                await NewService(db).UpdateEntityAsync(ownerId, created.Id, Change($"Writer {i}", SensitiveFieldOperation.Keep), created.Version);
                return true;
            }
            catch (PreconditionException ex) when (ex.ErrorCode == EntityErrorCodes.VersionStale)
            {
                return false;
            }
        }));

        results.Should().ContainSingle(saved => saved);
    }

    [SqlServerFact]
    public async Task Of_four_owner_roles_of_60_percent_sent_at_once_one_is_saved()
    {
        var created = await CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = database.NewContext();
            try
            {
                await NewService(db).AssignRoleAsync(ownerId, created.Id, new CreateEntityRoleRequest
                {
                    ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Owner, OwnershipPercent = 60
                });
                return true;
            }
            catch (ConflictException ex) when (ex.ErrorCode == EntityErrorCodes.ConcurrentChange)
            {
                return false;
            }
            catch (BusinessRuleException ex) when (ex.ErrorCode == EntityErrorCodes.RoleOwnershipExceeds100)
            {
                return false;
            }
        }));

        results.Should().ContainSingle(saved => saved);
        await using var check = database.NewContext();
        (await check.EntityRoles.Where(r => r.EntityId == created.Id).SumAsync(r => r.OwnershipPercent)).Should().Be(60);
    }

    [SqlServerFact]
    public async Task Children_created_at_once_are_saved_or_refused_and_move_the_parents_version()
    {
        var parent = await CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(async i =>
        {
            await using var db = database.NewContext();
            try
            {
                await NewService(db).CreateEntityAsync(ownerId,
                    new CreateEntityRequest { Name = $"Child {i}", Type = EntityType.Business, ParentEntityId = parent.Id });
                return true;
            }
            catch (ConflictException ex) when (ex.ErrorCode == EntityErrorCodes.ConcurrentChange)
            {
                return false;
            }
        }));

        (await FindAsync(parent.Id)).RowVersion.Should().NotEqual(Convert.FromHexString(parent.Version));
        await using var check = database.NewContext();
        results.Should().Contain(true);
        (await check.Entities.CountAsync(e => e.ParentEntityId == parent.Id)).Should().Be(results.Count(saved => saved));
    }

    [SqlServerFact]
    public async Task Down_and_Up_keep_every_entity()
    {
        var created = await CreateAsync();
        var before = await FindAsync(created.Id);

        await database.MigrateToAsync(BEFORE_ROW_VERSION);
        await database.MigrateToAsync(null);

        var after = await FindAsync(created.Id);
        after.Should().BeEquivalentTo(before, o => o.Excluding(e => e.RowVersion));
        after.RowVersion.Should().HaveCount(8);
    }

    private async Task ShouldLoseTheRaceAsync(EntityDto created, Func<EntityServiceImpl, Task> change)
    {
        var act = async () =>
        {
            await using var db = database.NewContext(beforeSave: async () =>
            {
                await using var other = database.NewContext();
                await NewService(other).UpdateEntityAsync(ownerId, created.Id, Change("Elsewhere", SensitiveFieldOperation.Replace, NEW_EIN), created.Version);
            });
            await change(NewService(db));
        };

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.VersionStale);
        var row = await FindAsync(created.Id);
        row.Name.Should().Be("Elsewhere");
        row.ProtectedValues.Should().Contain(NEW_EIN);
    }

    private static UpdateEntityRequest Change(string name, SensitiveFieldOperation operation, string? ein = null) => new()
    {
        Name = name,
        Sensitive = new EntitySensitiveChanges
        {
            Ein = new SensitiveFieldChange { Op = operation, Value = operation == SensitiveFieldOperation.Replace ? ein : null }
        }
    };

    private async Task<EntityDto> CreateAsync()
    {
        await using var db = database.NewContext();
        db.UserProfiles.Add(new UserProfileEntity { Id = ownerId, Email = $"{ownerId:N}@example.test", DisplayName = "Test Owner" });
        await db.SaveChangesAsync();

        return await NewService(db).CreateEntityAsync(ownerId, new CreateEntityRequest
        {
            Name = "Sample",
            Type = EntityType.Business,
            Sensitive = new EntitySensitiveChanges
            {
                Ein = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = FIRST_EIN }
            }
        });
    }

    private async Task<Entity> FindAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Entities.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    private EntityServiceImpl NewService(ApplicationDbContext db)
    {
        var authorization = new Mock<IAuthorizationService>();
        authorization
            .Setup(a => a.CheckAccessAsync(ownerId, ownerId, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));

        return new EntityServiceImpl(db, authorization.Object, Mock.Of<IContactResolver>(),
            new EntitySensitiveValues(new UnencryptedSensitiveValueProtector()), NullLogger<EntityServiceImpl>.Instance);
    }
}
