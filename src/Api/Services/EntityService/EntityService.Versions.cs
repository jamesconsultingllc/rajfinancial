using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Versioning;

namespace RajFinancial.Api.Services.EntityService;

/// <summary>
///     Changes are made only to the version of an entity that the client read.
/// </summary>
public partial class EntityService
{
    // The row version read with the entity guards the save against a change made since.
    private Task SaveChangeAsync(Guid entityId) =>
        db.SaveVersionedChangeAsync(ex => LogEntityConcurrentChange(ex, entityId), EntityVersionRule.Stale);

    [LoggerMessage(
        EventId = 3012,
        Level = LogLevel.Warning,
        Message = "Entity {EntityId} was changed by another request while it was being saved")]
    private partial void LogEntityConcurrentChange(Exception exception, Guid entityId);
}
