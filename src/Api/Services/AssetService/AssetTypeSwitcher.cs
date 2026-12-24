using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Api.Data.Configurations;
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
    ///     Marks the row for a switch and returns the tracked entity to write the other changes to. All
    ///     changes are saved by one UPDATE that also checks the row version.
    /// </summary>
    /// <remarks>
    ///     The returned entity is a <see cref="DepreciableAsset"/> in both directions, because only that
    ///     type maps the depreciation columns: they are filled in one direction and emptied in the
    ///     other. EF Core cannot change the type of a tracked object, so call <see cref="Complete"/>
    ///     after saving.
    /// </remarks>
    public static DepreciableAsset Begin(ApplicationDbContext db, Asset asset, bool toDepreciable)
    {
        var target = asset as DepreciableAsset ?? TrackAsDepreciable(db, asset);

        var discriminator = db.Entry(target).Property(AssetConfiguration.DISCRIMINATOR_PROPERTY);
        discriminator.CurrentValue = toDepreciable
            ? AssetConfiguration.DEPRECIABLE_DISCRIMINATOR
            : AssetConfiguration.ASSET_DISCRIMINATOR;
        discriminator.IsModified = true;

        return target;
    }

    /// <summary>
    ///     Stops tracking the switched entity, whose object type may no longer match its row.
    /// </summary>
    public static void Complete(ApplicationDbContext db, Asset switched) =>
        db.Entry(switched).State = EntityState.Detached;

    private static DepreciableAsset TrackAsDepreciable(ApplicationDbContext db, Asset asset)
    {
        db.Entry(asset).State = EntityState.Detached;

        var depreciable = new DepreciableAsset();
        db.Entry(depreciable).CurrentValues.SetValues(asset);
        db.Attach(depreciable);
        return depreciable;
    }
}
