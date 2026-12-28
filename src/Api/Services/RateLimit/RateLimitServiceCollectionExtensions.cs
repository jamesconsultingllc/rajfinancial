using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Middleware.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.RateLimit;

/// <summary>
///     Single entry-point for wiring the rate-limit subsystem into DI: options binding +
///     validation, <see cref="TableServiceClient" />, store, policy resolver, telemetry,
///     and middleware.
/// </summary>
public static class RateLimitServiceCollectionExtensions
{
    public static IServiceCollection AddRajFinancialRateLimit(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<RateLimitOptions>()
            // Runs before binding: a section-shaped endpoint would otherwise make the binder throw a
            // type error that does not name the setting (child keys only) or silently drop the
            // children (value and child keys). Fail startup with a key-only message instead.
            .Configure(_ => TableStorageAuthenticationSelector.RejectSectionShapedEndpoint<RateLimitOptions>(
                configuration, RateLimitStorageAuthenticationValidator.StorageTableServiceUriKey))
            .Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .PostConfigure(options =>
            {
                // An explicit null or object-shaped selector bypasses the type converter; mark it
                // undefined so startup validation rejects it instead of using the connection string.
                if (TableStorageAuthenticationSelector.IsPresentButNotAValue(
                        configuration, RateLimitStorageAuthenticationValidator.StorageAuthenticationKey))
                    options.StorageAuthentication = TableStorageAuthenticationConverter.Unrecognized;
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitOptions>, RateLimitOptionsValidator>();
        services.AddSingleton<IValidateOptions<RateLimitOptions>, RateLimitStorageAuthenticationValidator>();

        services.TryAddSingleton(TimeProvider.System);

        // Resolved only on the keyless path; never constructed for connection-string hosts.
        services.TryAddSingleton(TableStorageCredential.CreateSystemAssigned);

        // One validated read of the options chooses the authentication mode and, on the keyless path, builds the
        // client and reads the table name with it, whichever of the client or the store is resolved first.
        services.AddSingleton(ReadTableStorage);
        services.AddSingleton<TableServiceClient>(sp =>
            CreateTableServiceClient(sp, sp.GetRequiredService<RateLimitTableStorage>(), configuration));

        services.AddSingleton<IRateLimitPolicyResolver, DefaultRateLimitPolicyResolver>();

        services.AddSingleton<IRateLimitStore>(sp => CreateStore(sp, sp.GetRequiredService<RateLimitTableStorage>()));

        services.AddSingleton<RateLimitMiddleware>();

        return services;
    }

    private static RateLimitTableStorage ReadTableStorage(IServiceProvider sp)
    {
        // Read through the monitor: its value is the one startup validation, or the latest configuration reload,
        // validated. IOptions<T> keeps a separate cache that binds and validates a second copy when its Value is first read.
        var opts = sp.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue;
        return opts.StorageAuthentication switch
        {
            TableStorageAuthentication.ConnectionString => new(Keyless: null),
            TableStorageAuthentication.SystemAssignedManagedIdentity => new(new KeylessTable(
                TableStorageClientFactory.CreateKeyless(
                    sp, opts.StorageTableServiceUri, RateLimitStorageAuthenticationValidator.StorageTableServiceUriKey),
                opts.TableName)),
            _ => throw new InvalidOperationException(
                $"Unhandled {RateLimitStorageAuthenticationValidator.StorageAuthenticationKey} value. {TableStorageAuthenticationRules.ValueNotShown} " +
                "RateLimitStorageAuthenticationValidator should have rejected this at startup."),
        };
    }

    // The connection-string client is built only when TableServiceClient itself is resolved, so a replaced
    // TableServiceClient registration still means it is never built. As before AB#674, it reads its connection name from
    // IOptions<RateLimitOptions>, whose first read the host keeps.
    private static TableServiceClient CreateTableServiceClient(
        IServiceProvider sp, RateLimitTableStorage storage, IConfiguration configuration) =>
        storage.Keyless?.Client
        ?? CreateConnectionStringClient(configuration, sp.GetRequiredService<IOptions<RateLimitOptions>>().Value);

    private static TableStorageRateLimitStore CreateStore(IServiceProvider sp, RateLimitTableStorage storage) =>
        storage.Keyless is { } keyless
            // The keyless client, its no-create policy and its table name stay together; a replaced
            // TableServiceClient registration never applies to them.
            ? TableStoreActivator.Create<TableStorageRateLimitStore>(
                sp, keyless.Client, TableProvisioning.RequireExisting, keyless.TableName)
            // As before AB#674: whichever TableServiceClient DI resolves (a replacement included), the table created
            // if missing, and the table name read at first use.
            : TableStoreActivator.Create<TableStorageRateLimitStore>(
                sp, sp.GetRequiredService<TableServiceClient>(), TableProvisioning.CreateIfMissing, tableName: null);

    private static TableServiceClient CreateConnectionStringClient(IConfiguration configuration, RateLimitOptions opts)
    {
        var connectionString =
            configuration.GetConnectionString(opts.StorageConnectionName)
            ?? configuration[opts.StorageConnectionName]
            ?? Environment.GetEnvironmentVariable(opts.StorageConnectionName);

        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                $"Rate-limit storage connection '{opts.StorageConnectionName}' is not configured. " +
                "Set it via ConnectionStrings, top-level config, or environment variable.");

        return new TableServiceClient(connectionString);
    }

    // What one validated read of the options chose: on the keyless path, the client with the table name read with it;
    // on the connection-string path, nothing (that client reads its own options, as before AB#674).
    private sealed record RateLimitTableStorage(KeylessTable? Keyless);

    private sealed record KeylessTable(TableServiceClient Client, string TableName);
}
