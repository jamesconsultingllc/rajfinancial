using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Data;
using RajFinancial.Api.Data.Configurations;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Switches a stored asset between <see cref="Asset"/> and <see cref="DepreciableAsset"/> by
///     changing the discriminator of its row. The row is never deleted, so its ID, its version history
///     and everything that refers to it stay valid.
/// </summary>
internal static class AssetTypeSwitcher
{
    /// <summary>
    ///     Prepares a switch and returns the entity to write the other changes to. Save it with
    ///     <see cref="SaveAsync"/>: one UPDATE that also checks the row version.
    /// </summary>
    /// <remarks>
    ///     In SQL Server the returned entity is a <see cref="DepreciableAsset"/> in both directions,
    ///     because only that type maps the depreciation columns: they are filled in one direction and
    ///     emptied in the other. The in-memory database of Development stores each type apart, so there
    ///     the returned entity is a new object of the new type.
    /// </remarks>
    public static Asset Begin(ApplicationDbContext db, Asset asset, bool toDepreciable)
    {
        if (!db.Database.IsRelational())
            return CopyTo(db, asset, toDepreciable ? new DepreciableAsset() : new Asset());

        var target = asset as DepreciableAsset ?? TrackAsDepreciable(db, asset);

        var discriminator = db.Entry(target).Property(AssetConfiguration.DISCRIMINATOR_PROPERTY);
        discriminator.CurrentValue = toDepreciable
            ? AssetConfiguration.DEPRECIABLE_DISCRIMINATOR
            : AssetConfiguration.ASSET_DISCRIMINATOR;
        discriminator.IsModified = true;

        return target;
    }

    /// <summary>
    ///     Saves the switch and stops tracking the switched entity, whose object type may no longer match
    ///     its row.
    /// </summary>
    /// <exception cref="PreconditionException">The asset has changed since it was loaded.</exception>
    public static async Task SaveAsync(ApplicationDbContext db, ILogger logger, Asset loaded, Asset switched)
    {
        if (!db.Database.IsRelational())
        {
            // The in-memory database cannot replace an entity by one of another type in a single save.
            db.Remove(loaded);
            await db.SaveChangeAsync(logger, loaded.Id);
            db.Add(switched);
        }

        await db.SaveChangeAsync(logger, switched.Id);
        db.Entry(switched).State = EntityState.Detached;
    }

    private static DepreciableAsset TrackAsDepreciable(ApplicationDbContext db, Asset asset)
    {
        db.Entry(asset).State = EntityState.Detached;

        var depreciable = CopyTo(db, asset, new DepreciableAsset());
        db.Attach(depreciable);
        return depreciable;
    }

    private static T CopyTo<T>(ApplicationDbContext db, Asset asset, T copy) where T : Asset
    {
        db.Entry(copy).CurrentValues.SetValues(asset);
        return copy;
    }
}
