using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;

namespace RajFinancial.Api.HealthChecks;

/// <summary>
///     Readiness probe that verifies connectivity and checks for unapplied EF migrations.
/// </summary>
/// <remarks>
///     Always tests connectivity. Only successful migration checks are cached, so
///     a repaired database can pass the very next probe. EF InMemory has no history.
/// </remarks>
public sealed partial class DatabaseHealthCheck(
    ApplicationDbContext dbContext,
    IMemoryCache cache,
    ILogger<DatabaseHealthCheck> logger) : IHealthCheck
{
    private static readonly TimeSpan SchemaCheckLifetime = TimeSpan.FromSeconds(15);
    private static readonly ActivitySource ActivitySource = new(ObservabilityDomains.Testing);
    private const string DATABASE_PROBE = "Health.Database";

    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var activity = ActivitySource.StartActivity(DATABASE_PROBE);
        try
        {
            if (!await dbContext.Database.CanConnectAsync(cancellationToken))
                return new HealthCheckResult(
                    context.Registration.FailureStatus, "Database.CanConnectAsync returned false");

            if (dbContext.Database.IsRelational() && await HasPendingMigrationsAsync(cancellationToken))
            {
                LogPendingMigrations();
                return new HealthCheckResult(context.Registration.FailureStatus, "Database schema is not current");
            }

            return HealthCheckResult.Healthy("Database reachable");
        }
        catch (DbException ex)
        {
            LogDatabaseUnreachable(ex);
            return new HealthCheckResult(
                context.Registration.FailureStatus, "Database unreachable", ex);
        }
        catch (InvalidOperationException ex)
        {
            LogDatabaseUnreachable(ex);
            return new HealthCheckResult(
                context.Registration.FailureStatus, "Database unreachable", ex);
        }
    }

    private async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var key = (typeof(DatabaseHealthCheck), connection.DataSource, connection.Database);
        if (cache.TryGetValue(key, out _))
            return false;

        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
            return true;

        cache.Set(key, true, SchemaCheckLifetime);
        return false;
    }

    [LoggerMessage(EventId = 9900, Level = LogLevel.Warning, Message = "Database health check failed")]
    private partial void LogDatabaseUnreachable(Exception ex);

    [LoggerMessage(EventId = 9903, Level = LogLevel.Warning, Message = "Database readiness failed: migrations pending")]
    private partial void LogPendingMigrations();
}
