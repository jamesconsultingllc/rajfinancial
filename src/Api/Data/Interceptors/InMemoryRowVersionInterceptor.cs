using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Data.Interceptors;

/// <summary>
///     Gives assets a new row version on every save in the Development in-memory database, which does
///     not generate one as SQL Server does.
/// </summary>
/// <remarks>
///     That database also keeps each entity type apart, so changing an asset to a depreciable type
///     needs SQL Server.
/// </remarks>
internal sealed class InMemoryRowVersionInterceptor : SaveChangesInterceptor
{
    private const int ROW_VERSION_BYTES = 8;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var changed = eventData.Context?.ChangeTracker.Entries<Asset>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified) ?? [];
        foreach (var entry in changed)
        {
            var rowVersion = entry.Property(asset => asset.RowVersion);
            rowVersion.CurrentValue = Guid.NewGuid().ToByteArray()[..ROW_VERSION_BYTES];
            rowVersion.IsModified = entry.State == EntityState.Modified;
        }

        return ValueTask.FromResult(result);
    }
}
