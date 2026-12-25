using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;

namespace RajFinancial.Api.Tests.Data;

/// <summary>
///     Runs only when <see cref="SERVER_VARIABLE"/> names a local SQL Server, for example
///     <c>(localdb)\MSSQLLocalDB</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SqlServerFactAttribute : FactAttribute
{
    public const string SERVER_VARIABLE = "RAJFIN_TEST_SQL_SERVER";

    public SqlServerFactAttribute() => Skip = SkipReason;

    /// <summary>Why a test that needs SQL Server is skipped, or <c>null</c> when it can run.</summary>
    internal static string? SkipReason =>
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SERVER_VARIABLE))
            ? $"Set {SERVER_VARIABLE} to a local SQL Server to run this test."
            : null;
}

/// <summary>A theory that runs under the same condition as <see cref="SqlServerFactAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute() => Skip = SqlServerFactAttribute.SkipReason;
}

/// <summary>
///     A new, migrated database on a local SQL Server, reached through the application's own
///     registration, connection retries included. The database is dropped afterwards.
/// </summary>
public sealed class SqlServerTestDatabase : IAsyncLifetime
{
    private static readonly string[] LocalServerPrefixes = [@"(localdb)\", "localhost", "127.0.0.1"];

    private string? connectionString;

    public async Task InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable(SqlServerFactAttribute.SERVER_VARIABLE);
        if (string.IsNullOrWhiteSpace(server))
            return;

        if (!LocalServerPrefixes.Any(prefix => server.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("These tests create and drop a database, so they accept only a local server.");

        connectionString = new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = $"RajFinancial_Tests_{Guid.NewGuid():N}",
            IntegratedSecurity = true,
            TrustServerCertificate = true
        }.ConnectionString;

        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (connectionString is null)
            return;

        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }

    /// <summary>Moves the schema up or down to <paramref name="migration"/>, or up to the latest one.</summary>
    public async Task MigrateToAsync(string? migration)
    {
        await using var db = NewContext();
        await db.GetService<IMigrator>().MigrateAsync(migration);
    }

    /// <summary>Opens a connection for SQL that the model of the current code does not cover.</summary>
    public async Task<SqlConnection> OpenConnectionAsync()
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    /// <param name="beforeSave">Runs between the read and the save of the returned context.</param>
    internal ApplicationDbContext NewContext(Func<Task>? beforeSave = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SqlConnectionString"] = connectionString,
                ["UseManagedIdentity"] = "false"
            })
            .Build();
        var environment = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Production);

        var services = new ServiceCollection().AddApplicationDatabase(configuration, environment);
        if (beforeSave is not null)
            services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(new BeforeSaveInterceptor(beforeSave)));

        return services.BuildServiceProvider().GetRequiredService<ApplicationDbContext>();
    }
}
