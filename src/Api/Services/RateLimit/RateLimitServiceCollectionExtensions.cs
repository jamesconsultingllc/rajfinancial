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
        services.TryAddSingleton<TableStorageCredential>(TableStorageCredential.CreateSystemAssigned);

        // The client and its create-table policy are chosen together from one read of the
        // authentication mode, so they can never disagree, whichever is resolved first.
        services.AddSingleton(sp => CreateTableStorage(sp, configuration));
        services.AddSingleton<TableServiceClient>(sp => sp.GetRequiredService<RateLimitTableStorage>().Client);

        services.AddSingleton<IRateLimitPolicyResolver, DefaultRateLimitPolicyResolver>();

        services.AddSingleton<IRateLimitStore>(sp =>
        {
            var storage = sp.GetRequiredService<RateLimitTableStorage>();
            return ActivatorUtilities.CreateInstance<TableStorageRateLimitStore>(sp, storage.Client, storage.Provisioning);
        });

        services.AddSingleton<RateLimitMiddleware>();

        return services;
    }

    private static RateLimitTableStorage CreateTableStorage(IServiceProvider sp, IConfiguration configuration)
    {
        var opts = sp.GetRequiredService<IOptions<RateLimitOptions>>().Value;
        var authentication = opts.StorageAuthentication;
        return new(CreateTableServiceClient(sp, configuration, opts, authentication), TableStorageClientFactory.ProvisioningFor(authentication));
    }

    private static TableServiceClient CreateTableServiceClient(
        IServiceProvider sp, IConfiguration configuration, RateLimitOptions opts, TableStorageAuthentication authentication) =>
        authentication switch
        {
            TableStorageAuthentication.ConnectionString => CreateConnectionStringClient(configuration, opts),
            TableStorageAuthentication.SystemAssignedManagedIdentity => TableStorageClientFactory.CreateKeyless(
                sp, opts.StorageTableServiceUri, RateLimitStorageAuthenticationValidator.StorageTableServiceUriKey),
            _ => throw new InvalidOperationException(
                $"Unhandled {RateLimitStorageAuthenticationValidator.StorageAuthenticationKey} value (not shown). " +
                "RateLimitStorageAuthenticationValidator should have rejected this at startup."),
        };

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

    private sealed record RateLimitTableStorage(TableServiceClient Client, TableProvisioning Provisioning);
}
