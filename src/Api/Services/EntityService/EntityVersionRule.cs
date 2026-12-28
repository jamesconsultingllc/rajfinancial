using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Versioning;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Services.EntityService;

/// <summary>
///     The rule that a change is made only to the version of an entity that the client read.
/// </summary>
internal static class EntityVersionRule
{
    private const string VERSION_STALE_MESSAGE = "The entity has changed since it was read. Reload it and try again.";

    /// <summary>Call only after the caller is authorized: the answer tells whether the version is current.</summary>
    /// <exception cref="PreconditionException">The entity has changed since that version.</exception>
    public static void RequireCurrent(Entity entity, string expectedVersion)
    {
        if (RecordVersion.Format(entity.RowVersion) != expectedVersion)
            throw Stale();
    }

    public static PreconditionException Stale() => new(EntityErrorCodes.VersionStale, VERSION_STALE_MESSAGE);

    /// <summary>The answer to a change that was not sent with a version: the caller only has to try again.</summary>
    public static ConflictException ConcurrentChange() => new(
        EntityErrorCodes.ConcurrentChange,
        "The entity was changed by another request. Try again.");

    /// <summary>
    ///     A role or a child is part of what an entity's version covers. Writing the entity row in the same save
    ///     moves the version, and makes writes based on the same read of the entity conflict.
    /// </summary>
    public static void Touch(Entity entity) => entity.UpdatedAt = DateTimeOffset.UtcNow;
}
