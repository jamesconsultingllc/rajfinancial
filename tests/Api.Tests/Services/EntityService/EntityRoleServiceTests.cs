using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>
///     Unit tests for <see cref="Api.Services.EntityService.EntityService"/> role-management operations.
/// </summary>
public sealed class EntityRoleServiceTests : IDisposable
{
    private readonly ApplicationDbContext dbContext;
    private readonly Api.Services.EntityService.EntityService service;
    private readonly Mock<IContactResolver> contactMock;

    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");

    public EntityRoleServiceTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        dbContext = new ApplicationDbContext(options);

        var authMock = new Mock<IAuthorizationService>();
        authMock.Setup(a => a.CheckAccessAsync(OwnerId, OwnerId, DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner));

        var logger = new Mock<ILogger<Api.Services.EntityService.EntityService>>();
        contactMock = new Mock<IContactResolver>();
        contactMock
            .Setup(c => c.EnsureOwnedByAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        service = new Api.Services.EntityService.EntityService(dbContext, authMock.Object, contactMock.Object, new Api.Services.EntityService.EntitySensitiveValues(new Api.Services.AssetService.Sensitive.UnencryptedSensitiveValueProtector()), logger.Object);
    }

    public void Dispose()
    {
        dbContext.Dispose();
    }

    [Fact]
    public async Task AssignRole_BusinessOwner_ReturnsDto()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner,
            IsSignatory = true,
            IsPrimary = true,
            SortOrder = 0,
            OwnershipPercent = 100
        };

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, request);

        result.Should().NotBeNull();
        result.Id.Should().NotBeEmpty();
        result.RoleType.Should().Be(EntityRoleType.Owner);
        result.OwnershipPercent.Should().Be(100);
    }

    [Fact]
    public async Task AssignRole_TrustTrustee_ReturnsDto()
    {
        var entity = await SeedEntityAsync(EntityType.Trust, "Family Trust");

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Trustee,
            IsSignatory = true,
            IsPrimary = true,
            SortOrder = 0
        };

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, request);

        result.RoleType.Should().Be(EntityRoleType.Trustee);
    }

    [Fact]
    public async Task AssignRole_TrustRoleOnBusiness_ThrowsBusinessRuleException()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Trustee,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0
        };

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, request);

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleInvalidForEntityType);
    }

    [Fact]
    public async Task AssignRole_BusinessRoleOnTrust_ThrowsBusinessRuleException()
    {
        var entity = await SeedEntityAsync(EntityType.Trust, "Family Trust");

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Officer,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0
        };

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, request);

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleInvalidForEntityType);
    }

    [Fact]
    public async Task AssignRole_OwnershipExceeds100_ThrowsBusinessRuleException()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        dbContext.EntityRoles.Add(new EntityRole
        {
            Id = Guid.NewGuid(),
            EntityId = entity.Id,
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner,
            OwnershipPercent = 75m
        });
        await dbContext.SaveChangesAsync();

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner,
            OwnershipPercent = 30,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 1
        };

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, request);

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleOwnershipExceeds100);
    }

    [Fact]
    public async Task AssignRole_BeneficialInterest_ReturnsDto()
    {
        var entity = await SeedEntityAsync(EntityType.Trust, "Family Trust");

        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Beneficiary,
            BeneficialInterestPercent = 50,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0
        };

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, request);

        result.RoleType.Should().Be(EntityRoleType.Beneficiary);
        result.BeneficialInterestPercent.Should().Be(50);
    }

    // =========================================================================
    // Percentage guards: non-finite input, boundaries, totals and ordering
    // (AB#1191). Direct service callers bypass the HTTP validator.
    // =========================================================================

    [Theory]
    [InlineData(double.NaN, false)]
    [InlineData(double.NaN, true)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.PositiveInfinity, true)]
    [InlineData(double.NegativeInfinity, false)]
    [InlineData(double.NegativeInfinity, true)]
    public async Task AssignRole_BusinessOwnerNonFiniteOwnership_ThrowsOutOfRangeWithoutMutation(
        double ownershipPercent, bool hasPriorAllocation)
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        if (hasPriorAllocation)
            await SeedAllocationAsync(entity.Id, EntityRoleType.Owner, 40m);
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => service.AssignRoleAsync(
            OwnerId, entity.Id, AllocationRequest(EntityRoleType.Owner, ownershipPercent));

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleOwnershipOutOfRange);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    [Theory]
    [InlineData(double.NaN, false)]
    [InlineData(double.NaN, true)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.PositiveInfinity, true)]
    [InlineData(double.NegativeInfinity, false)]
    [InlineData(double.NegativeInfinity, true)]
    public async Task AssignRole_TrustBeneficiaryNonFiniteInterest_ThrowsOutOfRangeWithoutMutation(
        double beneficialInterestPercent, bool hasPriorAllocation)
    {
        var entity = await SeedEntityAsync(EntityType.Trust, "Family Trust");
        if (hasPriorAllocation)
            await SeedAllocationAsync(entity.Id, EntityRoleType.Beneficiary, 40m);
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => service.AssignRoleAsync(
            OwnerId, entity.Id, AllocationRequest(EntityRoleType.Beneficiary, beneficialInterestPercent));

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleBeneficialInterestOutOfRange);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    public static TheoryData<EntityRoleType, double, decimal> InclusiveBoundaryCases => new()
    {
        { EntityRoleType.Owner, 0d, 0m },
        { EntityRoleType.Owner, 100d, 100m },
        { EntityRoleType.Beneficiary, 0d, 0m },
        { EntityRoleType.Beneficiary, 100d, 100m }
    };

    [Theory]
    [MemberData(nameof(InclusiveBoundaryCases))]
    public async Task AssignRole_AllocationAtInclusiveBoundary_PersistsValue(
        EntityRoleType roleType, double percent, decimal expectedStored)
    {
        var entity = await SeedEntityAsync(EntityTypeFor(roleType), "Boundary Entity");

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, percent));

        AllocationOf(result).Should().Be(percent);
        var stored = await dbContext.EntityRoles.AsNoTracking().SingleAsync(r => r.Id == result.Id);
        AllocationOf(stored).Should().Be(expectedStored);
    }

    [Theory]
    [InlineData(EntityRoleType.Owner, -0.01, EntityErrorCodes.RoleOwnershipOutOfRange)]
    [InlineData(EntityRoleType.Owner, 100.01, EntityErrorCodes.RoleOwnershipOutOfRange)]
    [InlineData(EntityRoleType.Beneficiary, -0.01, EntityErrorCodes.RoleBeneficialInterestOutOfRange)]
    [InlineData(EntityRoleType.Beneficiary, 100.01, EntityErrorCodes.RoleBeneficialInterestOutOfRange)]
    public async Task AssignRole_AllocationOutsideFiniteRange_ThrowsFieldOutOfRange(
        EntityRoleType roleType, double percent, string expectedCode)
    {
        var entity = await SeedEntityAsync(EntityTypeFor(roleType), "Range Entity");
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, percent));

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(expectedCode);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    public static TheoryData<EntityRoleType, decimal, double> ExactTotalCases => new()
    {
        { EntityRoleType.Owner, 40m, 60d },
        { EntityRoleType.Owner, 66.66m, 33.34 },
        { EntityRoleType.Beneficiary, 40m, 60d },
        { EntityRoleType.Beneficiary, 66.66m, 33.34 }
    };

    [Theory]
    [MemberData(nameof(ExactTotalCases))]
    public async Task AssignRole_AllocationTotalExactly100OnEntity_PersistsIgnoringOtherEntities(
        EntityRoleType roleType, decimal priorPercent, double percent)
    {
        var entity = await SeedEntityAsync(EntityTypeFor(roleType), "Target Entity");
        var otherEntity = await SeedEntityAsync(EntityTypeFor(roleType), "Other Entity");
        await SeedAllocationAsync(entity.Id, roleType, priorPercent);
        await SeedAllocationAsync(otherEntity.Id, roleType, 90m);

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, percent));

        AllocationOf(result).Should().Be(percent);
        var rolesOnEntity = await dbContext.EntityRoles.AsNoTracking()
            .Where(r => r.EntityId == entity.Id)
            .ToListAsync();
        rolesOnEntity.Sum(r => AllocationOf(r) ?? 0m).Should().Be(100m);
    }

    [Theory]
    [InlineData(EntityRoleType.Owner, 60.01, EntityErrorCodes.RoleOwnershipExceeds100)]
    [InlineData(EntityRoleType.Owner, 60.0001, EntityErrorCodes.RoleOwnershipExceeds100)]
    [InlineData(EntityRoleType.Beneficiary, 60.01, EntityErrorCodes.RoleBeneficialInterestExceeds100)]
    [InlineData(EntityRoleType.Beneficiary, 60.0001, EntityErrorCodes.RoleBeneficialInterestExceeds100)]
    public async Task AssignRole_AllocationTotalAbove100AcrossExistingRoles_ThrowsFieldExceedsWithoutMutation(
        EntityRoleType roleType, double percent, string expectedCode)
    {
        var entity = await SeedEntityAsync(EntityTypeFor(roleType), "Full Entity");
        await SeedAllocationAsync(entity.Id, roleType, 20m);
        await SeedAllocationAsync(entity.Id, roleType, 20m);
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, percent));

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(expectedCode);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    [Theory]
    [InlineData(EntityRoleType.Owner)]
    [InlineData(EntityRoleType.Beneficiary)]
    public async Task AssignRole_NullAllocation_PersistsNullAndSkipsTotals(EntityRoleType roleType)
    {
        var entity = await SeedEntityAsync(EntityTypeFor(roleType), "Null Entity");
        await SeedAllocationAsync(entity.Id, roleType, 60m);
        await SeedAllocationAsync(entity.Id, roleType, 60m);

        var result = await service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, null));

        AllocationOf(result).Should().BeNull();
        var stored = await dbContext.EntityRoles.AsNoTracking().SingleAsync(r => r.Id == result.Id);
        AllocationOf(stored).Should().BeNull();
    }

    [Theory]
    [InlineData(EntityType.Business, EntityRoleType.Owner)]
    [InlineData(EntityType.Trust, EntityRoleType.Beneficiary)]
    [InlineData(EntityType.Trust, EntityRoleType.Owner)]
    public async Task AssignRole_NonFiniteAllocationWhenAuthorizationDenies_ThrowsNotFoundBeforeContactCheck(
        EntityType entityType, EntityRoleType roleType)
    {
        var strictContactMock = new Mock<IContactResolver>(MockBehavior.Strict);
        var deniedService = CreateServiceDenyingAccess(strictContactMock.Object);
        var entity = await SeedEntityAsync(entityType, "Denied Entity");
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => deniedService.AssignRoleAsync(
            Guid.NewGuid(), entity.Id, AllocationRequest(roleType, double.NaN));

        var ex = await act.Should().ThrowAsync<NotFoundException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.NotFound);
        ex.Which.Message.Should().Be(Api.Services.EntityService.EntityDbErrors.NotFound(entity.Id).Message);
        strictContactMock.VerifyNoOtherCalls();
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    [Theory]
    [InlineData(EntityType.Business, EntityRoleType.Owner)]
    [InlineData(EntityType.Trust, EntityRoleType.Beneficiary)]
    [InlineData(EntityType.Trust, EntityRoleType.Owner)]
    public async Task AssignRole_NonFiniteAllocationWithUnownedContact_ThrowsContactNotFound(
        EntityType entityType, EntityRoleType roleType)
    {
        contactMock.Reset();
        contactMock
            .Setup(c => c.EnsureOwnedByAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException(EntityErrorCodes.RoleContactNotFound, "Contact not found."));
        var entity = await SeedEntityAsync(entityType, "Contact Entity");
        var before = await SnapshotRolesAsync(entity.Id);

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, AllocationRequest(roleType, double.NaN));

        var ex = await act.Should().ThrowAsync<NotFoundException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleContactNotFound);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    [Theory]
    [InlineData(EntityType.Trust, EntityRoleType.Owner, true, EntityErrorCodes.RoleInvalidForEntityType)]
    [InlineData(EntityType.Business, EntityRoleType.Officer, true, EntityErrorCodes.RoleOwnershipNotAllowed)]
    [InlineData(EntityType.Trust, EntityRoleType.Trustee, false, EntityErrorCodes.RoleBeneficialInterestNotAllowed)]
    public async Task AssignRole_NonFinitePercentOnRoleOrFieldMismatch_ThrowsCompatibilityCode(
        EntityType entityType, EntityRoleType roleType, bool sendOwnership, string expectedCode)
    {
        var entity = await SeedEntityAsync(entityType, "Mismatch Entity");
        var before = await SnapshotRolesAsync(entity.Id);
        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = roleType,
            OwnershipPercent = sendOwnership ? double.NaN : null,
            BeneficialInterestPercent = sendOwnership ? null : double.NaN,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0
        };

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, request);

        var ex = await act.Should().ThrowAsync<BusinessRuleException>();
        ex.Which.ErrorCode.Should().Be(expectedCode);
        await AssertRolesUnchangedAsync(entity.Id, before);
    }

    private static EntityType EntityTypeFor(EntityRoleType roleType) =>
        roleType == EntityRoleType.Owner ? EntityType.Business : EntityType.Trust;

    private static CreateEntityRoleRequest AllocationRequest(EntityRoleType roleType, double? percent) => new()
    {
        ContactId = Guid.NewGuid(),
        RoleType = roleType,
        OwnershipPercent = roleType == EntityRoleType.Owner ? percent : null,
        BeneficialInterestPercent = roleType == EntityRoleType.Beneficiary ? percent : null,
        IsSignatory = false,
        IsPrimary = false,
        SortOrder = 1
    };

    private static double? AllocationOf(EntityRoleDto role) =>
        role.RoleType == EntityRoleType.Owner ? role.OwnershipPercent : role.BeneficialInterestPercent;

    private static decimal? AllocationOf(EntityRole role) =>
        role.RoleType == EntityRoleType.Owner ? role.OwnershipPercent : role.BeneficialInterestPercent;

    private async Task SeedAllocationAsync(Guid entityId, EntityRoleType roleType, decimal percent)
    {
        dbContext.EntityRoles.Add(new EntityRole
        {
            Id = Guid.NewGuid(),
            EntityId = entityId,
            ContactId = Guid.NewGuid(),
            RoleType = roleType,
            OwnershipPercent = roleType == EntityRoleType.Owner ? percent : null,
            BeneficialInterestPercent = roleType == EntityRoleType.Beneficiary ? percent : null
        });
        await dbContext.SaveChangesAsync();
    }

    private sealed record PersistedRole(
        Guid Id,
        Guid EntityId,
        Guid ContactId,
        EntityRoleType RoleType,
        string? Title,
        decimal? OwnershipPercent,
        decimal? BeneficialInterestPercent,
        bool IsSignatory,
        bool IsPrimary,
        int SortOrder,
        DateTimeOffset? EffectiveDate,
        DateTimeOffset? EndDate,
        string? Notes);

    private Task<List<PersistedRole>> SnapshotRolesAsync(Guid entityId) =>
        dbContext.EntityRoles.AsNoTracking()
            .Where(r => r.EntityId == entityId)
            .OrderBy(r => r.Id)
            .Select(r => new PersistedRole(
                r.Id, r.EntityId, r.ContactId, r.RoleType, r.Title,
                r.OwnershipPercent, r.BeneficialInterestPercent,
                r.IsSignatory, r.IsPrimary, r.SortOrder,
                r.EffectiveDate, r.EndDate, r.Notes))
            .ToListAsync();

    private async Task AssertRolesUnchangedAsync(Guid entityId, List<PersistedRole> before)
    {
        (await SnapshotRolesAsync(entityId)).Should().Equal(before);
        dbContext.ChangeTracker.Entries<EntityRole>()
            .Should().NotContain(e => e.State != EntityState.Unchanged);
    }

    private Api.Services.EntityService.EntityService CreateServiceDenyingAccess(IContactResolver contactResolver)
    {
        var deniedAuth = new Mock<IAuthorizationService>();
        deniedAuth
            .Setup(a => a.CheckAccessAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Deny());

        return new Api.Services.EntityService.EntityService(
            dbContext,
            deniedAuth.Object,
            contactResolver,
            new Api.Services.EntityService.EntitySensitiveValues(new Api.Services.AssetService.Sensitive.UnencryptedSensitiveValueProtector()),
            Mock.Of<ILogger<Api.Services.EntityService.EntityService>>());
    }

    [Fact]
    public async Task GetRoles_ReturnsAllRolesForEntity()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        dbContext.EntityRoles.AddRange(
            new EntityRole
            {
                Id = Guid.NewGuid(), EntityId = entity.Id,
                ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Owner
            },
            new EntityRole
            {
                Id = Guid.NewGuid(), EntityId = entity.Id,
                ContactId = Guid.NewGuid(), RoleType = EntityRoleType.Officer
            });
        await dbContext.SaveChangesAsync();

        var results = await service.GetRolesAsync(OwnerId, entity.Id);

        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task RemoveRole_Exists_Succeeds()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        var role = new EntityRole
        {
            Id = Guid.NewGuid(),
            EntityId = entity.Id,
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner
        };
        dbContext.EntityRoles.Add(role);
        await dbContext.SaveChangesAsync();

        await service.RemoveRoleAsync(OwnerId, entity.Id, role.Id);

        var inDb = await dbContext.EntityRoles.FindAsync(role.Id);
        inDb.Should().BeNull();
    }

    [Fact]
    public async Task RemoveRole_NotFound_ThrowsNotFoundException()
    {
        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");

        var act = () => service.RemoveRoleAsync(OwnerId, entity.Id, Guid.NewGuid());

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // =========================================================================
    // IContactResolver integration (Phase 1 cross-tenant guard)
    // =========================================================================

    [Fact]
    public async Task AssignRole_ResolverRejectsContact_ThrowsRoleContactNotFound()
    {
        // Re-stub the resolver to reject every id (prod-default behavior)
        contactMock.Reset();
        contactMock
            .Setup(c => c.EnsureOwnedByAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException(
                EntityErrorCodes.RoleContactNotFound, "Contact not found."));

        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0,
            OwnershipPercent = 50
        };

        var act = () => service.AssignRoleAsync(OwnerId, entity.Id, request);

        var ex = await act.Should().ThrowAsync<NotFoundException>();
        ex.Which.ErrorCode.Should().Be(EntityErrorCodes.RoleContactNotFound);

        // Role must not have been persisted
        dbContext.EntityRoles.Should().BeEmpty();
    }

    [Fact]
    public async Task AssignRole_ResolverCalledWithSuppliedContactIdAndEntityOwner()
    {
        // Verify the service passes the caller-supplied ContactId *and* the
        // entity's owner userId (not the request's userId, not a hardcoded one).
        Guid? capturedContactId = null;
        Guid? capturedUserId = null;
        contactMock.Reset();
        contactMock
            .Setup(c => c.EnsureOwnedByAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, CancellationToken>((cid, uid, _) =>
            {
                capturedContactId = cid;
                capturedUserId = uid;
            })
            .Returns(Task.CompletedTask);

        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        var suppliedContactId = Guid.NewGuid();
        var request = new CreateEntityRoleRequest
        {
            ContactId = suppliedContactId,
            RoleType = EntityRoleType.Owner,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0,
            OwnershipPercent = 50
        };

        await service.AssignRoleAsync(OwnerId, entity.Id, request);

        capturedContactId.Should().Be(suppliedContactId);
        capturedUserId.Should().Be(OwnerId);
    }

    [Fact]
    public async Task AssignRole_ResolverNotConsultedWhenAuthorizationDenies()
    {
        // Ordering guard: if auth fails, the resolver must not be called —
        // otherwise a caller could probe contact existence without being
        // authorized for the target entity.
        var strangerAuthMock = new Mock<IAuthorizationService>();
        strangerAuthMock
            .Setup(a => a.CheckAccessAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(),
                DataCategories.Entities, It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Deny());

        // Strict mock with no setup — any invocation fails the test.
        var strictContactMock = new Mock<IContactResolver>(MockBehavior.Strict);

        var strangerService = new Api.Services.EntityService.EntityService(
            dbContext,
            strangerAuthMock.Object,
            strictContactMock.Object,
            new Api.Services.EntityService.EntitySensitiveValues(new Api.Services.AssetService.Sensitive.UnencryptedSensitiveValueProtector()),
            Mock.Of<ILogger<Api.Services.EntityService.EntityService>>());

        var entity = await SeedEntityAsync(EntityType.Business, "Acme LLC");
        var stranger = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
        var request = new CreateEntityRoleRequest
        {
            ContactId = Guid.NewGuid(),
            RoleType = EntityRoleType.Owner,
            IsSignatory = false,
            IsPrimary = false,
            SortOrder = 0,
            OwnershipPercent = 50
        };

        var act = () => strangerService.AssignRoleAsync(stranger, entity.Id, request);

        // Auth denial surfaces as NotFound (IDOR defense). Resolver never called.
        await act.Should().ThrowAsync<NotFoundException>();
        strictContactMock.VerifyNoOtherCalls();
    }

    private async Task<Entity> SeedEntityAsync(EntityType type, string name)
    {
        var entity = new Entity
        {
            Id = Guid.NewGuid(),
            UserId = OwnerId,
            Type = type,
            Name = name,
            Slug = name.ToLowerInvariant().Replace(' ', '-'),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        dbContext.Entities.Add(entity);
        await dbContext.SaveChangesAsync();
        return entity;
    }
}
