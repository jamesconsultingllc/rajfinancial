using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Data;

/// <summary>
///     The application model on SQLite: column types SQLite can create, and row versions set on save,
///     as SQL Server does.
/// </summary>
internal sealed class SqliteApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : ApplicationDbContext(options)
{
    private const int ROW_VERSION_BYTES = 8;

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<Asset>().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var version = new byte[ROW_VERSION_BYTES];
            Random.Shared.NextBytes(version);
            entry.Property(a => a.RowVersion).CurrentValue = version;
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(entity => entity.GetDeclaredProperties()))
            property.SetColumnType(null);

        modelBuilder.Entity<Asset>().Property(a => a.RowVersion).ValueGeneratedNever().IsConcurrencyToken();
    }
}
