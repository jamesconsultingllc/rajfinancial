using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Data;
using RajFinancial.Api.HealthChecks;

namespace RajFinancial.Api.Tests.HealthChecks;

/// <summary>
///     Unit tests for <see cref="DatabaseHealthCheck"/>.
/// </summary>
public class DatabaseHealthCheckTests
{
    private static readonly HealthCheckContext ReadyContext = new()
    {
        Registration = new HealthCheckRegistration(
            "database",
            instance: new NoopHealthCheck(),
            failureStatus: HealthStatus.Unhealthy,
            tags: null),
    };

    [Fact]
    public async Task Reachable_database_with_one_missing_migration_recovers_after_it_is_applied()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite("Data Source=:memory:").Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.OpenConnectionAsync();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = new DatabaseHealthCheck(db, cache, NullLogger<DatabaseHealthCheck>.Instance);

        // Simulate only EF history, not SQL Server migrations against SQLite.
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
        var migrations = db.Database.GetMigrations().ToArray();
        migrations.Should().NotBeEmpty();
        foreach (var id in migrations.Skip(1))
            await RecordMigrationAsync(id);

        var behind = await sut.CheckHealthAsync(ReadyContext);

        behind.Status.Should().Be(HealthStatus.Unhealthy);
        behind.Description.Should().NotContain(migrations[0]);
        behind.Data.Should().BeEmpty();

        await RecordMigrationAsync(migrations[0]);
        var current = await sut.CheckHealthAsync(ReadyContext);
        current.Status.Should().Be(HealthStatus.Healthy);

        await db.Database.ExecuteSqlRawAsync(history.GetDeleteScript(migrations[0]));
        var nextProbe = new DatabaseHealthCheck(db, cache, NullLogger<DatabaseHealthCheck>.Instance);
        (await nextProbe.CheckHealthAsync(ReadyContext)).Status.Should().Be(HealthStatus.Healthy,
            "a fresh successful schema check is reused across probes");
        cache.Compact(1);
        (await nextProbe.CheckHealthAsync(ReadyContext)).Status.Should().Be(HealthStatus.Unhealthy,
            "a cache miss must recheck migration history");

        Task RecordMigrationAsync(string id) =>
            db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion())));
    }

    [Fact]
    public async Task Healthy_When_Database_Reachable()
    {
        await using var dbContext = CreateInMemoryContext();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = new DatabaseHealthCheck(dbContext, cache, NullLogger<DatabaseHealthCheck>.Instance);

        var result = await sut.CheckHealthAsync(ReadyContext);

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Description.Should().Be("Database reachable");
    }

    [Fact]
    public async Task Healthy_Result_Ignores_FailureStatus_From_Registration()
    {
        // Sanity check: a Healthy result must always be Healthy regardless of the
        // registration's FailureStatus — FailureStatus only applies to the failure branches.
        await using var dbContext = CreateInMemoryContext();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = new DatabaseHealthCheck(dbContext, cache, NullLogger<DatabaseHealthCheck>.Instance);

        var degradedContext = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(
                "database",
                instance: new NoopHealthCheck(),
                failureStatus: HealthStatus.Degraded,
                tags: null),
        };

        var result = await sut.CheckHealthAsync(degradedContext);

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    private static ApplicationDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"db-health-{Guid.NewGuid()}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new ApplicationDbContext(options);
    }

    private sealed class NoopHealthCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Healthy());
    }
}
