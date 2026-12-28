using System.Globalization;
using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.RateLimit;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.StepDefinitions.Storage;

/// <summary>
/// Per-scenario state for <c>KeylessTableStorage.feature</c>. It builds the real rate-limit and AI
/// registrations for the stores a scenario configures, with a synthetic <see cref="TableStorageCredential"/>
/// registered first, so no scenario can reach a real identity endpoint. Every fallback connection name is
/// mapped to a loopback-only connection with a synthetic key, so a regression onto the legacy path targets a
/// closed loopback port, never a real account (the runner's proxy settings are not controlled; AC11).
/// Reqnroll creates the context for a scenario's first step; its constructor, after every other initializer, clears
/// the token-file variable, and Reqnroll disposes the context after the scenario, which restores the value it found
/// even if disposing the provider throws. <see cref="KeylessTableStorageHooks"/> checks that restoration through the
/// real teardown, before each scenario and after the feature.
/// </summary>
public sealed class KeylessTableStorageContext : IDisposable
{
    private const string FALLBACK_CONNECTION_NAME = SyntheticStorageConnection.ExampleLegacyName;

    private readonly TokenExchangeVariableScope tokenFile;
    private readonly Dictionary<string, string?> settings = BaseSettings();
    private readonly HashSet<KeylessTableStore> stores = [];
    private readonly List<Action<IServiceCollection>> extraRegistrations = [];
    private string environment = StubHostEnvironment.Production;
    private bool confirmFallbackNamed;
    private int storesBuilt;
    private int identitiesCreated;
    private RecordingConfigurationSource? reads;
    private ServiceProvider? provider;

    // Cleared last, so a failing initializer never leaves the variable cleared without a context to restore it.
    public KeylessTableStorageContext() => tokenFile = TokenExchangeVariableScope.Clear();

    /// <summary>The synthetic managed identity behind the keyless credential; it never acquires a real token.</summary>
    internal SyntheticTokenCredential Identity { get; private set; } = SyntheticTokenCredential.NeverCalled();

    /// <summary>How many times the keyless credential created its identity client.</summary>
    internal int IdentitiesCreated => Volatile.Read(ref identitiesCreated);

    /// <summary>
    /// How many times the real registrations built either store, whoever resolved it: a step, or startup validation.
    /// </summary>
    internal int StoresBuilt => Volatile.Read(ref storesBuilt);

    internal CapturingLoggerProvider Logs { get; } = new();

    /// <summary>What startup validation threw, if anything.</summary>
    internal Exception? StartupFailure { get; private set; }

    /// <summary>What the last confirm-store operation threw, if anything.</summary>
    internal Exception? OperationFailure { get; set; }

    internal RateLimitDecision? Decision { get; set; }

    /// <summary>
    /// Sets the token-file variable to <see cref="KeylessCredentialInputs.TokenFilePath"/>, or clears it, through
    /// the context's scope; disposing the context restores the value the scenario started with.
    /// </summary>
    internal void SetTokenFileVariable(bool set) =>
        tokenFile.Set(set ? KeylessCredentialInputs.TokenFilePath : null);

    internal void UseConnectionString(KeylessTableStore store)
    {
        stores.Add(store);
        if (store == KeylessTableStore.ConfirmationToken)
            settings[StorageConfigurationKeys.ConfirmConnectionStringName] = SyntheticStorageConnection.DeployedConnectionName;
    }

    /// <summary>Switches the store to the managed identity; a null endpoint leaves the endpoint unset.</summary>
    internal void UseManagedIdentity(KeylessTableStore store, string? endpoint)
    {
        stores.Add(store);
        settings[store.AuthenticationKey] = StorageAuthenticationModes.SystemAssignedManagedIdentity;
        if (endpoint is null)
            settings.Remove(store.TableServiceUriKey);
        else
            settings[store.TableServiceUriKey] = endpoint;
        // Startup rejects a connection name on the keyless confirm store, so a keyless store configures none.
        if (store == KeylessTableStore.ConfirmationToken)
            settings.Remove(StorageConfigurationKeys.ConfirmConnectionStringName);
    }

    internal void Configure(string key, string value) => settings[key] = value;

    /// <summary>
    /// Adds a registration after the real ones, before the check that the synthetic credential still wins, so an added
    /// registration can't replace it unnoticed. Only the context's own tests use it, to make disposing the services fail.
    /// </summary>
    internal void Register(Action<IServiceCollection> registration) => extraRegistrations.Add(registration);

    internal void UseEnvironment(string name) => environment = name;

    internal void IdentityCannotIssueTokens() => Identity = SyntheticTokenCredential.FailingWithMarker();

    internal void ValidateStartup() =>
        StartupFailure = Record.Exception(() => Provider.GetRequiredService<IStartupValidator>().Validate());

    internal void ResolveStores()
    {
        foreach (var store in stores)
            StoreOf(store);
    }

    internal object StoreOf(KeylessTableStore store)
    {
        if (store == KeylessTableStore.RateLimit)
            return Provider.GetRequiredService<IRateLimitStore>();

        NameTheKeylessConfirmStoreFallback();
        return Provider.GetRequiredService<IConfirmationTokenStore>();
    }

    internal TableServiceClient ClientOf(KeylessTableStore store) => TableStoreProbe.ClientOf(StoreOf(store));

    internal void AssertNoConnectionStringLookups(KeylessTableStore store) =>
        reads!.AssertNoConnectionStringLookups(
            store.TableServiceUriKey, SyntheticStorageConnection.ShadowedNames(FALLBACK_CONNECTION_NAME));

    public void Dispose()
    {
        try
        {
            provider?.Dispose();
        }
        finally
        {
            tokenFile.Dispose();
        }
    }

    private ServiceProvider Provider => provider ??= Build();

    // Names the keyless confirm store's fallback once, before the store is first resolved (AC11).
    private void NameTheKeylessConfirmStoreFallback()
    {
        if (confirmFallbackNamed
            || !settings.TryGetValue(KeylessTableStore.ConfirmationToken.AuthenticationKey, out var authentication)
            || authentication != StorageAuthenticationModes.SystemAssignedManagedIdentity)
            return;

        confirmFallbackNamed = true;
        KeylessConfirmFallback.Name(Provider, FALLBACK_CONNECTION_NAME);
    }

    private ServiceProvider Build()
    {
        reads = new RecordingConfigurationSource(new Dictionary<string, string?>(settings));
        var configuration = new ConfigurationBuilder().Add(reads).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(environment));
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        services.AddSingleton(new TableStorageCredential(() =>
        {
            Interlocked.Increment(ref identitiesCreated);
            return Identity;
        }));

        var testCredential = TestCredentialRegistration.Find(services);
        if (stores.Contains(KeylessTableStore.ConfirmationToken))
            services.AddRajFinancialAi(configuration);
        if (stores.Contains(KeylessTableStore.RateLimit))
            services.AddRajFinancialRateLimit(configuration);
        foreach (var register in extraRegistrations)
            register(services);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        CountBuilds<IRateLimitStore>(services, stores.Contains(KeylessTableStore.RateLimit));
        CountBuilds<IConfirmationTokenStore>(services, stores.Contains(KeylessTableStore.ConfirmationToken));
        return services.BuildServiceProvider();
    }

    // Wraps the store's real registration, keeping its factory and lifetime, so a step can tell whether anything has
    // built the store yet. A configured store with nothing to wrap would leave the count at zero, so it throws instead.
    private void CountBuilds<TStore>(IServiceCollection services, bool configured)
    {
        var wrapped = 0;
        for (var i = 0; i < services.Count; i++)
        {
            var registered = services[i];
            if (registered.ServiceType != typeof(TStore) || registered.IsKeyedService)
                continue;

            var build = registered.ImplementationFactory
                ?? throw new InvalidOperationException($"{typeof(TStore).Name} is no longer registered through a factory.");
            services[i] = ServiceDescriptor.Describe(typeof(TStore), sp =>
            {
                Interlocked.Increment(ref storesBuilt);
                return build(sp);
            }, registered.Lifetime);
            wrapped++;
        }

        if (configured && wrapped == 0)
            throw new InvalidOperationException($"{typeof(TStore).Name} has no registration whose builds can be counted.");
    }

    private static Dictionary<string, string?> BaseSettings()
    {
        var values = new Dictionary<string, string?>(RequiredRateLimitSettings.PremiumAiTierPolicy)
        {
            [StorageConfigurationKeys.ConfirmStorageType] = nameof(AiConfirmTokenStorageType.Azure),
            [StorageConfigurationKeys.RateLimitRetryAttempts] =
                SyntheticRateLimitPolicies.SingleAttempt.ToString(CultureInfo.InvariantCulture),
            [StorageConfigurationKeys.RateLimitJitterMaxMs] =
                SyntheticRateLimitPolicies.NoJitterMs.ToString(CultureInfo.InvariantCulture),
            // A test-specific legacy name, never the rate-limit default (AC11), so a fallback is attributable.
            [StorageConfigurationKeys.RateLimitConnectionName] = FALLBACK_CONNECTION_NAME,
        };
        foreach (var (key, value) in RequiredAiSettings.AnthropicProvider)
            values[key] = value;
        return SyntheticStorageConnection.WithLoopbackShadows(values, FALLBACK_CONNECTION_NAME);
    }
}
