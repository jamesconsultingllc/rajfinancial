using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using EntityServiceImpl = RajFinancial.Api.Services.EntityService.EntityService;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>
///     Entity versions on a relational database. <see cref="EntityVersionSqlTests"/> repeats the saves
///     that happen at the same time on SQL Server.
/// </summary>
public sealed class EntityVersionTests : IDisposable
{
    private const string OLD_VERSION = "00000000000000ff";
    private const string EIN = "00-0001111";
    private const string OTHER_EIN = "00-0002222";

    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000031");

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly Mock<IAuthorizationService> authorization = new();

    public EntityVersionTests()
    {
        connection.Open();
        authorization
            .Setup(a => a.CheckAccessAsync(OwnerId, OwnerId, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));

        using var db = NewContext();
        db.Database.EnsureCreated();
        db.Set<UserProfileEntity>().Add(new UserProfileEntity { Id = OwnerId, Email = "owner@example.test", DisplayName = "Test Owner" });
        db.SaveChanges();
    }

    public void Dispose() => connection.Dispose();

    [Fact]
    public async Task Every_response_carries_the_current_version_and_an_update_replaces_it()
    {
        var created = await CreateAsync();

        var updated = await UpdateAsync(created.Id, Named("Other"), created.Version);

        created.Version.Should().MatchRegex("^[0-9a-f]{16}$");
        updated.Version.Should().NotBe(created.Version);
        (await RunAsync(s => s.GetEntityByIdAsync(OwnerId, created.Id))).Version.Should().Be(updated.Version);
        (await RunAsync(s => s.GetEntitiesAsync(OwnerId, OwnerId))).Single().Version.Should().Be(updated.Version);
    }

    [Fact]
    public async Task The_personal_entity_has_a_version()
    {
        var personal = await RunAsync(s => s.EnsurePersonalEntityAsync(OwnerId));

        personal.Version.Should().MatchRegex("^[0-9a-f]{16}$");
        (await RunAsync(s => s.EnsurePersonalEntityAsync(OwnerId))).Version.Should().Be(personal.Version);
    }

    [Theory]
    [InlineData(SensitiveFieldOperation.Replace)]
    [InlineData(SensitiveFieldOperation.Clear)]
    public async Task An_outdated_save_changes_neither_the_entity_nor_its_protected_value(SensitiveFieldOperation operation)
    {
        var created = await CreateAsync();
        var current = await UpdateAsync(created.Id, Named("Current"), created.Version);
        var before = await FindAsync(created.Id);

        await ShouldBeStaleAsync(s => s.UpdateEntityAsync(OwnerId, created.Id, Ein(operation), created.Version));

        (await FindAsync(created.Id)).Should().BeEquivalentTo(before);
        (await RunAsync(s => s.GetEntityByIdAsync(OwnerId, created.Id))).Version.Should().Be(current.Version);
    }

    [Fact]
    public async Task An_outdated_delete_removes_neither_the_entity_nor_its_roles()
    {
        var created = await CreateAsync();
        await AddRoleAsync(created.Id);

        await ShouldBeStaleAsync(s => s.DeleteEntityAsync(OwnerId, created.Id, OLD_VERSION));

        await using var db = NewContext();
        (await db.Entities.CountAsync()).Should().Be(1);
        (await db.EntityRoles.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(SensitiveFieldOperation.Replace)]
    [InlineData(SensitiveFieldOperation.Clear)]
    public async Task A_save_cannot_overwrite_a_change_made_after_it_was_read(SensitiveFieldOperation operation)
    {
        var created = await CreateAsync();

        await ShouldBeStaleAsync(
            s => s.UpdateEntityAsync(OwnerId, created.Id, Ein(operation), created.Version),
            afterRead: () => UpdateAsync(created.Id, Named("Elsewhere"), created.Version));

        var row = await FindAsync(created.Id);
        row.Name.Should().Be("Elsewhere");
        row.ProtectedValues.Should().Contain(EIN);
    }

    [Fact]
    public async Task A_delete_cannot_remove_a_change_it_has_not_seen()
    {
        var created = await CreateAsync();
        await AddRoleAsync(created.Id);

        await ShouldBeStaleAsync(
            s => s.DeleteEntityAsync(OwnerId, created.Id, created.Version),
            afterRead: () => UpdateAsync(created.Id, Named("Elsewhere"), created.Version));

        await using var db = NewContext();
        (await db.Entities.SingleAsync()).Name.Should().Be("Elsewhere");
        (await db.EntityRoles.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Assigning_and_removing_a_role_replace_the_entity_version()
    {
        var created = await CreateAsync();

        var role = await RunAsync(s => s.AssignRoleAsync(OwnerId, created.Id, Owner(60)));
        var assigned = await VersionAsync(created.Id);
        await RunAsync(async s =>
        {
            await s.RemoveRoleAsync(OwnerId, created.Id, role.Id);
            return true;
        });

        assigned.Should().NotBe(created.Version);
        (await VersionAsync(created.Id)).Should().NotBe(assigned).And.NotBe(created.Version);
    }

    [Fact]
    public async Task A_delete_based_on_the_version_before_a_role_was_assigned_removes_nothing()
    {
        var created = await CreateAsync();
        await RunAsync(s => s.AssignRoleAsync(OwnerId, created.Id, Owner(60)));

        await ShouldBeStaleAsync(s => s.DeleteEntityAsync(OwnerId, created.Id, created.Version));

        await using var db = NewContext();
        (await db.Entities.CountAsync()).Should().Be(1);
        (await db.EntityRoles.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_role_assigned_while_another_was_being_checked_is_refused_and_the_total_holds()
    {
        var created = await CreateAsync();

        var act = async () =>
        {
            await using var db = NewContext(beforeSave: () => RunAsync(s => s.AssignRoleAsync(OwnerId, created.Id, Owner(60))));
            await NewService(db).AssignRoleAsync(OwnerId, created.Id, Owner(60));
        };

        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.ConcurrentChange);
        await using var check = NewContext();
        (await check.EntityRoles.SingleAsync()).OwnershipPercent.Should().Be(60);
    }

    [Fact]
    public async Task A_role_removed_while_the_entity_changed_is_refused()
    {
        var created = await CreateAsync();
        var role = await RunAsync(s => s.AssignRoleAsync(OwnerId, created.Id, Owner(60)));

        var act = async () =>
        {
            await using var db = NewContext(beforeSave: () => RunAsync(s => s.AssignRoleAsync(OwnerId, created.Id, Owner(10))));
            await NewService(db).RemoveRoleAsync(OwnerId, created.Id, role.Id);
        };

        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.ConcurrentChange);
        await using var check = NewContext();
        (await check.EntityRoles.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Creating_and_deleting_a_child_replace_the_parents_version()
    {
        var parent = await CreateAsync();

        var child = await CreateChildAsync(parent.Id, "Child");
        var withChild = await VersionAsync(parent.Id);
        await RunAsync(async s =>
        {
            await s.DeleteEntityAsync(OwnerId, child.Id, child.Version);
            return true;
        });

        withChild.Should().NotBe(parent.Version);
        (await VersionAsync(parent.Id)).Should().NotBe(withChild).And.NotBe(parent.Version);
    }

    [Fact]
    public async Task A_child_created_while_its_parent_changed_is_refused_and_can_be_sent_again()
    {
        var parent = await CreateAsync();

        var act = async () =>
        {
            await using var db = NewContext(beforeSave: () => CreateChildAsync(parent.Id, "First"));
            await NewService(db).CreateEntityAsync(OwnerId, Child(parent.Id, "Second"));
        };

        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.ConcurrentChange);
        await CreateChildAsync(parent.Id, "Second");
        (await RunAsync(s => s.GetEntityByIdAsync(OwnerId, parent.Id))).ChildEntityCount.Should().Be(2);
    }

    [Fact]
    public async Task A_parent_that_gained_a_child_meanwhile_is_not_deleted()
    {
        var parent = await CreateAsync();

        await ShouldBeStaleAsync(
            s => s.DeleteEntityAsync(OwnerId, parent.Id, parent.Version),
            afterRead: () => CreateChildAsync(parent.Id, "Child"));

        await using var db = NewContext();
        (await db.Entities.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task A_child_delete_while_its_parent_changed_is_refused_and_keeps_the_child()
    {
        var parent = await CreateAsync();
        var child = await CreateChildAsync(parent.Id, "Child");

        var act = async () =>
        {
            await using var db = NewContext(beforeSave: () => CreateChildAsync(parent.Id, "Sibling"));
            await NewService(db).DeleteEntityAsync(OwnerId, child.Id, child.Version);
        };

        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.ConcurrentChange);
        (await VersionAsync(child.Id)).Should().Be(child.Version);
    }

    private static CreateEntityRoleRequest Owner(double percent) =>
        new() { ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Owner, OwnershipPercent = percent };

    private static CreateEntityRequest Child(Guid parentId, string name) =>
        new() { Name = name, Type = EntityType.Business, ParentEntityId = parentId };

    private Task<EntityDto> CreateChildAsync(Guid parentId, string name) =>
        RunAsync(s => s.CreateEntityAsync(OwnerId, Child(parentId, name)));

    private async Task<string> VersionAsync(Guid id) => (await RunAsync(s => s.GetEntityByIdAsync(OwnerId, id))).Version;

    private static UpdateEntityRequest Named(string name) => new() { Name = name };

    private static UpdateEntityRequest Ein(SensitiveFieldOperation operation) => new()
    {
        Name = "Outdated",
        Sensitive = new EntitySensitiveChanges
        {
            Ein = new SensitiveFieldChange
            {
                Op = operation,
                Value = operation == SensitiveFieldOperation.Replace ? OTHER_EIN : null
            }
        }
    };

    private Task<EntityDto> CreateAsync() => RunAsync(s => s.CreateEntityAsync(OwnerId, new CreateEntityRequest
    {
        Name = "Sample",
        Type = EntityType.Business,
        Sensitive = new EntitySensitiveChanges
        {
            Ein = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = EIN }
        }
    }));

    private Task<EntityDto> UpdateAsync(Guid id, UpdateEntityRequest request, string version) =>
        RunAsync(s => s.UpdateEntityAsync(OwnerId, id, request, version));

    // Added directly: the service accepts no contact until there is a contacts table.
    private async Task AddRoleAsync(Guid entityId)
    {
        await using var db = NewContext();
        db.EntityRoles.Add(new EntityRole { Id = Guid.NewGuid(), EntityId = entityId, ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Owner });
        await db.SaveChangesAsync();
    }

    private async Task ShouldBeStaleAsync(Func<EntityServiceImpl, Task> change, Func<Task>? afterRead = null)
    {
        var act = async () =>
        {
            await using var db = NewContext(afterRead);
            await change(NewService(db));
        };
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.VersionStale);
    }

    private async Task<Entity> FindAsync(Guid id)
    {
        await using var db = NewContext();
        return await db.Entities.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    private async Task<T> RunAsync<T>(Func<EntityServiceImpl, Task<T>> action)
    {
        await using var db = NewContext();
        return await action(NewService(db));
    }

    private EntityServiceImpl NewService(ApplicationDbContext db) => new(
        db,
        authorization.Object,
        Mock.Of<IContactResolver>(),
        new EntitySensitiveValues(new UnencryptedSensitiveValueProtector()),
        NullLogger<EntityServiceImpl>.Instance);

    private ApplicationDbContext NewContext(Func<Task>? beforeSave = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection);
        if (beforeSave is not null)
            options.AddInterceptors(new BeforeSaveInterceptor(beforeSave));

        return new SqliteApplicationDbContext(options.Options);
    }
}
