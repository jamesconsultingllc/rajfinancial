using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Api.Services.Versioning;

namespace RajFinancial.Api.Tests.Data;

internal static class EntityVersions
{
    /// <summary>The stored version of an entity, or a version of nothing when there is no such entity.</summary>
    public static string EntityVersion(this ApplicationDbContext db, Guid entityId) =>
        RecordVersion.Format(db.Entities.AsNoTracking().Where(e => e.Id == entityId).Select(e => e.RowVersion).SingleOrDefault() ?? []);
}
