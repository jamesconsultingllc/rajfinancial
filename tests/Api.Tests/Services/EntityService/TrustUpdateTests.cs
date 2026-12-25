using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Api.Validators.Entities;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Trust;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Access;
using Service = RajFinancial.Api.Services.EntityService.EntityService;

namespace RajFinancial.Api.Tests.Services.EntityService;

/// <summary>Checks authorization order and tracked state before the update is saved.</summary>
public sealed class TrustUpdateTests
{
    private static readonly TrustEntityMetadata Invalid = new()
    {
        Category = TrustCategory.Revocable, CreationMethod = TrustCreationMethod.Testamentary,
        Type = TrustType.Other, TaxStatus = TrustTaxStatus.Grantor, IncomeTreatment = TrustIncomeTreatment.Complex
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidTrustUpdate_does_not_mutate_tracked_fields_or_disclose_denied_entities(bool authorized)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var entity = new Entity
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Name = "Original", Slug = "original",
            Type = EntityType.Trust, Trust = new TrustEntityMetadata { Type = TrustType.Family }
        };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();
        var original = db.Entry(entity).CurrentValues.Clone();
        var caller = authorized ? entity.UserId : Guid.NewGuid();
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(a => a.CheckAccessAsync(caller, entity.UserId, DataCategories.Entities, AccessType.Full))
            .ReturnsAsync(authorized
                ? AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner)
                : AccessDecision.Deny());
        var service = new Service(db, auth.Object, Mock.Of<IContactResolver>(), new Api.Services.EntityService.EntitySensitiveValues(new Api.Services.AssetService.Sensitive.UnencryptedSensitiveValueProtector()), NullLogger<Service>.Instance);
        var request = new UpdateEntityRequest
        {
            Name = "Changed", IsActive = false, StorageConnectionId = Guid.NewGuid(), Trust = Invalid
        };

        var act = () => service.UpdateEntityAsync(caller, entity.Id, request, db.EntityVersion(entity.Id));

        if (authorized)
        {
            var failure = (await act.Should().ThrowAsync<ValidationException>()).Which;
            var creation = new CreateEntityRequestValidator().Validate(new CreateEntityRequest
            {
                Name = request.Name, Type = EntityType.Trust, Trust = Invalid
            });
            creation.Errors.Select(e => e.ErrorCode).Should().Equal(
                EntityErrorCodes.TrustTestamentaryMustBeIrrevocable,
                EntityErrorCodes.TrustOtherTypeDescriptionRequired,
                EntityErrorCodes.TrustGrantorCannotHaveIncomeTreatment);
            failure.Message.Should().Be(creation.Errors[0].ErrorMessage);
            failure.Errors.Should().ContainSingle().Which.Key.Should().Be(nameof(request.Trust));
            failure.Errors![nameof(request.Trust)].Should().BeEquivalentTo(creation.Errors.Select(e => e.ErrorMessage),
                options => options.WithStrictOrdering());
        }
        else
        {
            (await act.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(EntityErrorCodes.NotFound);
        }
        db.ChangeTracker.HasChanges().Should().BeFalse();
        db.Entry(entity).CurrentValues.ToObject().Should().BeEquivalentTo(original.ToObject());
    }
}
