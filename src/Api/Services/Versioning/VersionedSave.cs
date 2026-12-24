using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Services.Versioning;

/// <summary>
///     The save of a change that is based on a version of a record.
/// </summary>
internal static class VersionedSave
{
    /// <summary>
    ///     Saves. When the row has changed since it was read, nothing is written,
    ///     <paramref name="log"/> records it and the exception of <paramref name="stale"/> is thrown.
    /// </summary>
    public static async Task SaveVersionedChangeAsync(
        this DbContext db,
        Action<DbUpdateConcurrencyException> log,
        Func<PreconditionException> stale)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            log(ex);
            throw stale();
        }
    }
}
