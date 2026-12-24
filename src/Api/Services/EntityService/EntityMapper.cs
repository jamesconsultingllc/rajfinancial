using RajFinancial.Api.Services.Versioning;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Business;
using RajFinancial.Shared.Contracts.Entities.Trust;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Services.EntityService;

/// <summary>
///     Pure mapping functions between EF entity types and wire DTOs for the Entity aggregate.
///     Exposed as extension methods so call sites read naturally (<c>entity.ToDto()</c>).
/// </summary>
internal static class EntityMapper
{
    public static EntityDto ToDto(this Entity entity) => new()
    {
        Id = entity.Id,
        Type = entity.Type,
        Name = entity.Name,
        Slug = entity.Slug,
        ParentEntityId = entity.ParentEntityId,
        IsActive = entity.IsActive,
        CreatedAt = entity.CreatedAt.UtcDateTime,
        UpdatedAt = entity.UpdatedAt?.UtcDateTime,
        Business = entity.Type == EntityType.Business ? Returnable(entity.Business) : null,
        Trust = entity.Type == EntityType.Trust ? Returnable(entity.Trust) : null,
        Sensitive = EntitySensitiveValues.ToDto(entity.ProtectedValueSuffixes),
        Version = RecordVersion.Format(entity.RowVersion)
    };

    public static EntityDetailDto ToDetailDto(this Entity entity) => new()
    {
        Id = entity.Id,
        Type = entity.Type,
        Name = entity.Name,
        Slug = entity.Slug,
        ParentEntityId = entity.ParentEntityId,
        StorageConnectionId = entity.StorageConnectionId,
        IsActive = entity.IsActive,
        CreatedAt = entity.CreatedAt.UtcDateTime,
        UpdatedAt = entity.UpdatedAt?.UtcDateTime,
        Business = entity.Type == EntityType.Business ? Returnable(entity.Business) : null,
        Trust = entity.Type == EntityType.Trust ? Returnable(entity.Trust) : null,
        Roles = entity.Roles.Select(r => r.ToRoleDto()).ToArray(),
        ChildEntityCount = entity.ChildEntities.Count,
        Sensitive = EntitySensitiveValues.ToDto(entity.ProtectedValueSuffixes),
        Version = RecordVersion.Format(entity.RowVersion)
    };

    // The metadata of an entity just saved is the object the request carried, so the retired
    // request-only member is cleared here as well as refused by the validators. No serializer writes
    // LegacyEin; it is cleared so that a response object never holds it.
    private static BusinessEntityMetadata? Returnable(BusinessEntityMetadata? metadata) =>
        metadata is null or { RetiredEin: null, UnrecognizedMembers: null, LegacyEin: null }
            ? metadata
            : metadata with { RetiredEin = null, UnrecognizedMembers = null, LegacyEin = null };

    private static TrustEntityMetadata? Returnable(TrustEntityMetadata? metadata) =>
        metadata is null or { RetiredEin: null, UnrecognizedMembers: null, LegacyEin: null }
            ? metadata
            : metadata with { RetiredEin = null, UnrecognizedMembers = null, LegacyEin = null };

    public static EntityRoleDto ToRoleDto(this EntityRole role) => new()
    {
        Id = role.Id,
        EntityId = role.EntityId,
        ContactId = role.ContactId,
        RoleType = role.RoleType,
        Title = role.Title,
        OwnershipPercent = role.OwnershipPercent.HasValue ? (double)role.OwnershipPercent.Value : null,
        BeneficialInterestPercent = role.BeneficialInterestPercent.HasValue
            ? (double)role.BeneficialInterestPercent.Value
            : null,
        IsSignatory = role.IsSignatory,
        IsPrimary = role.IsPrimary,
        SortOrder = role.SortOrder,
        EffectiveDate = role.EffectiveDate?.UtcDateTime,
        EndDate = role.EndDate?.UtcDateTime,
        Notes = role.Notes
    };
}
