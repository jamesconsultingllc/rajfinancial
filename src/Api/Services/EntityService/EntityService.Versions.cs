using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Versioning;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Services.EntityService;

/// <summary>
///     Changes are made only to the version of an entity that the client read.
/// </summary>
public partial class EntityService
{
    // The row version read with the entity guards the save against a change made since.
    private Task SaveChangeAsync(Guid entityId) =>
        db.SaveVersionedChangeAsync(ex => LogEntityConcurrentChange(ex, entityId), EntityVersionRule.Stale);

    // For a change that was not sent with a version: the caller only has to try again.
    private async Task SaveRelatedChangeAsync(Guid entityId)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            LogEntityConcurrentChange(ex, entityId);
            throw EntityVersionRule.ConcurrentChange();
        }
    }

    // The delete of a child also writes its parent. The version is stale only if the deleted entity changed.
    private async Task SaveDeleteAsync(Entity entity)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            LogEntityConcurrentChange(ex, entity.Id);
            var unchanged = await db.Entities
                .AsNoTracking()
                .AnyAsync(e => e.Id == entity.Id && e.RowVersion == entity.RowVersion);
            throw unchanged ? EntityVersionRule.ConcurrentChange() : EntityVersionRule.Stale();
        }
    }

    [LoggerMessage(
        EventId = 3012,
        Level = LogLevel.Warning,
        Message = "Entity {EntityId} was changed by another request while it was being saved")]
    private partial void LogEntityConcurrentChange(Exception exception, Guid entityId);
}
