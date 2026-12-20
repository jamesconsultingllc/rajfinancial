using System.Diagnostics;
using System.Reflection;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens.Storage;

/// <summary>
/// AB#674 S1: opt-in keyless (system-assigned managed identity) Table Storage path for the
/// confirm-token store through the real <c>AddRajFinancialAi</c> registration, plus per-store
/// isolation against the rate-limit store. Credentials are synthetic and fail before any request
/// is sent, so no test acquires a token or touches the network. Account names are fictitious.
/// </summary>
public sealed class ConfirmTokenStoreAuthenticationTests
{
    private const string KeylessAccount = "examplecffake01";
    private const string KeylessEndpoint = "https://" + KeylessAccount + ".table.core.windows.net/";
    private const string RateLimitKeylessAccount = "examplerlfake01";
    private const string RateLimitKeylessEndpoint = "https://" + RateLimitKeylessAccount + ".table.core.windows.net/";
    private const string DevelopmentStorage = "UseDevelopmentStorage=true";
    private const string KeylessMode = "SystemAssignedManagedIdentity";
    private const string RequestFailedReason = "request_failed";
    private const string StorageScope = TableStorageCredential.StorageScope;
    private const string StoreUnavailableMessage = "Confirmation token store unavailable.";

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new()
            {
                ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "AzureStorageConnection",
                ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
            },
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker());
            }));

        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        AccountOf(store).Should().Be("devstoreaccount1");
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.CreateIfMissing,
            "the legacy path still creates a missing table, as on a fresh Azurite instance");
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = "AB674_CT_LOOKUP_" + Guid.NewGuid().ToString("N");
        try
        {
            Environment.SetEnvironmentVariable(name, SyntheticConnectionString("examplecfenv01"));

            AccountFor(new() { ["ConnectionStrings:" + name] = SyntheticConnectionString("examplecfcs01"), [name] = SyntheticConnectionString("examplecftop01") })
                .Should().Be("examplecfcs01");
            AccountFor(new() { [name] = SyntheticConnectionString("examplecftop01") })
                .Should().Be("examplecftop01");
            AccountFor([]).Should().Be("examplecfenv01");
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        string AccountFor(Dictionary<string, string?> settings)
        {
            settings["Ai:Safety:Confirm:Storage:ConnectionStringName"] = name;
            using var provider = BuildProvider(settings);
            return AccountOf(provider.GetRequiredService<IConfirmationTokenStore>());
        }
    }

    // The production registration is the only TableStorageCredential construction in the API
    // assembly (CreateSystemAssigned; proven from IL by the architecture tests), so this checks that a
    // registered TokenCredential is ignored and the identity client is not created on resolution.
    [Fact]
    public void Keyless_production_default_ignores_a_registered_TokenCredential_and_defers_the_identity()
    {
        var sentinel = SyntheticTokenCredential.NeverCalled();
        using var provider = BuildProvider(
            new()
            {
                ["Ai:Safety:Confirm:Storage:Authentication"] = KeylessMode,
                ["Ai:Safety:Confirm:Storage:TableServiceUri"] = KeylessEndpoint,
            },
            configure: services => services.AddSingleton<TokenCredential>(sentinel));

        var store = provider.GetRequiredService<IConfirmationTokenStore>();
        var credential = provider.GetRequiredService<TableStorageCredential>();

        AccountOf(store).Should().Be(KeylessAccount);
        TableStorageCredentialProbe.IsInnerCreated(credential).Should().BeFalse(
            "building the keyless store must not create the identity client");
        sentinel.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Keyless_issue_fails_closed_without_creating_the_table_or_using_an_available_connection_string(
        bool identityEndpointTimesOut)
    {
        var credential = identityEndpointTimesOut
            ? SyntheticTokenCredential.TimingOutWithMarker()
            : SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var (thrown, activity) = await CaptureAsync(() => IssueAsync(store));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        credential.Calls.Should().Be(1, "the sanitized token failure is not retried per operation");
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == StorageScope);
        activity.StatusDescription.Should().Be(RequestFailedReason,
            "identity mode must skip CreateIfNotExists, so the first failure is the entity write, not table init");
        AssertSanitizedLogs(logs);
    }

    [Fact]
    public async Task Keyless_claim_fails_closed_with_the_sanitized_storage_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var (thrown, activity) = await CaptureAsync(
            () => store.ClaimAsync("raw-token", "subject-hash", new string('b', 64), CancellationToken.None));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        credential.Calls.Should().Be(1, "the sanitized token failure is not retried per operation");
        activity.StatusDescription.Should().Be(RequestFailedReason);
        AssertSanitizedLogs(logs);
    }

    [Fact]
    public async Task Keyless_complete_fails_closed_with_the_sanitized_storage_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var (thrown, _) = await CaptureAsync(
            () => store.CompleteAsync("raw-token", "subject-hash", "{}", CancellationToken.None));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        AssertSanitizedLogs(logs);
    }

    [Fact]
    public async Task Keyless_abandon_and_cleanup_stay_best_effort_and_log_only_the_sanitized_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var abandon = () => store.AbandonAsync("raw-token", "subject-hash", CancellationToken.None);
        var cleanup = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        await abandon.Should().NotThrowAsync();
        AssertSanitizedLogs(logs.Entries);
        var callsBeforeCleanup = credential.Calls;
        var entriesBeforeCleanup = logs.Entries.Count;

        (await cleanup.Should().NotThrowAsync()).Which.Should().Be(0);

        credential.Calls.Should().BeGreaterThan(callsBeforeCleanup, "cleanup must reach storage itself");
        AssertSanitizedLogs(logs.Entries.Skip(entriesBeforeCleanup).ToList());
        AssertNoConnectionStringLookups(reads);
    }

    [Fact]
    public async Task Keyless_confirm_store_with_connection_string_rate_limit_keeps_each_store_on_its_own_path()
    {
        var credentialResolutions = 0;
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? recorded = null;
        using var provider = BuildProvider(
            WithFallbackConnection(new()
            {
                ["Ai:Safety:Confirm:Storage:Authentication"] = KeylessMode,
                ["Ai:Safety:Confirm:Storage:TableServiceUri"] = KeylessEndpoint,
                ["RateLimit:StorageConnectionName"] = "MissingRateLimitConnection",
            }),
            includeRateLimit: true,
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => credential);
            }),
            source: values => recorded = new RecordingConfigurationSource(values));
        GiveTheValidatedConfirmStoreAFallbackName(provider);

        var store = provider.GetRequiredService<IConfirmationTokenStore>();
        var rateLimitClient = () => provider.GetRequiredService<TableServiceClient>();
        var (thrown, _) = await CaptureAsync(() => IssueAsync(store));

        AccountOf(store).Should().Be(KeylessAccount);
        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(recorded!);
        credential.Calls.Should().BeGreaterThan(0, "the confirm store authenticates with the identity credential");
        credentialResolutions.Should().Be(1);
        rateLimitClient.Should().Throw<InvalidOperationException>()
            .WithMessage("Rate-limit storage connection 'MissingRateLimitConnection' is not configured.*");
    }

    [Fact]
    public void Keyless_rate_limit_with_connection_string_confirm_store_keeps_each_store_on_its_own_path()
    {
        using var provider = BuildProvider(
            new()
            {
                ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "MissingConfirmConnection",
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = RateLimitKeylessEndpoint,
            },
            includeRateLimit: true,
            configure: services => services.AddSingleton(
                new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var rateLimitClient = provider.GetRequiredService<TableServiceClient>();
        var confirmStore = () => provider.GetRequiredService<IConfirmationTokenStore>();

        rateLimitClient.AccountName.Should().Be(RateLimitKeylessAccount);
        confirmStore.Should().Throw<InvalidOperationException>()
            .WithMessage("AI confirmation-token storage connection 'MissingConfirmConnection' is not configured.*");
    }

    [Fact]
    public void Undefined_authentication_value_is_rejected_through_registration_without_echoing_it()
    {
        using var provider = BuildProvider(new() { ["Ai:Safety:Confirm:Storage:Authentication"] = "7" });

        var act = () => provider.GetRequiredService<IOptions<AiOptions>>().Value;

        var failure = act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AiOptionsValidator.ConfirmStorageAuthenticationKey, StringComparison.Ordinal)).Which;
        failure.Should().Contain("not a defined value").And.NotContain("7");
    }

    [Fact]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it()
    {
        using var provider = BuildProvider(new()
        {
            ["Ai:Safety:Confirm:Storage:Authentication"] = "sig=" + SyntheticTokenCredential.InertMarker,
        });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AiOptionsValidator.ConfirmStorageAuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain("sig=");
    }

    // Only an absent setting means ConnectionString; an explicit blank or malformed selector fails
    // startup for every backend instead of silently selecting the connection string.
    [Theory]
    [InlineData("", nameof(AiConfirmTokenStorageType.Azure), "Production")]
    [InlineData("   ", nameof(AiConfirmTokenStorageType.Azure), "Production")]
    [InlineData("1\u0000", nameof(AiConfirmTokenStorageType.Azure), "Production")]
    [InlineData("", nameof(AiConfirmTokenStorageType.InMemory), "Development")]
    [InlineData(SyntheticTokenCredential.InertMarker, nameof(AiConfirmTokenStorageType.InMemory), "Development")]
    public void Explicit_blank_or_malformed_authentication_fails_startup_validation(
        string value, string storageType, string environment)
    {
        using var provider = BuildProvider(
            new()
            {
                ["Ai:Safety:Confirm:Storage:Type"] = storageType,
                ["Ai:Safety:Confirm:Storage:Authentication"] = value,
                ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "AzureStorageConnection",
                ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
            },
            environment: environment);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AiOptionsValidator.ConfirmStorageAuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    // The binder does not call the converter for an explicit null or a section with child keys,
    // so these shapes are detected separately and rejected like any other malformed selector.
    [Theory]
    [InlineData("null")]
    [InlineData("child")]
    [InlineData("value-and-child")]
    public void Explicit_null_or_object_shaped_authentication_fails_startup_validation(string shape)
    {
        const string key = AiOptionsValidator.ConfirmStorageAuthenticationKey;
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
        };
        switch (shape)
        {
            case "null":
                settings[key] = null;
                break;
            case "child":
                settings[key + ":Mode"] = SyntheticTokenCredential.InertMarker;
                break;
            default:
                settings[key] = "ConnectionString";
                settings[key + ":Mode"] = SyntheticTokenCredential.InertMarker;
                break;
        }

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(key, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    // With child keys only, the binder throws a type error that does not name the setting; with a value
    // as well, it silently drops the children. Either shape fails startup with a key-only message, in either mode.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Section_shaped_endpoint_fails_startup_validation(bool keyless, bool withValue)
    {
        const string key = AiOptionsValidator.ConfirmStorageTableServiceUriKey;
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
            [key + ":Value"] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AiOptionsValidator.ConfirmStorageAuthenticationKey] = KeylessMode;
        if (withValue)
            settings[key] = KeylessEndpoint;

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            key + " must be a single value, not a section with child keys. The configured value is not shown.");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(KeylessAccount);
    }

    private const string KeylessInDevelopmentFailure =
        $"{AiOptionsValidator.ConfirmStorageAuthenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} " +
        $"is not supported in Development; use {nameof(TableStorageAuthentication.ConnectionString)} (Azurite) locally.";

    private const string InvalidEndpointFailure =
        $"{AiOptionsValidator.ConfirmStorageTableServiceUriKey} {TableStorageEndpointRules.InvalidEndpointMessage}";

    private const string HalfAppliedSwitchFailure =
        $"{AiOptionsValidator.ConfirmStorageTableServiceUriKey} must not be set unless " +
        $"{AiOptionsValidator.ConfirmStorageAuthenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} " +
        "(prevents a half-applied switch). The configured value is not shown.";

    [Theory]
    [InlineData(KeylessMode, null, new[] { KeylessInDevelopmentFailure, InvalidEndpointFailure })]
    [InlineData("ConnectionString", KeylessEndpoint, new[] { HalfAppliedSwitchFailure })]
    [InlineData("ConnectionString", "   ", new[] { HalfAppliedSwitchFailure })]
    public void InMemory_backend_still_rejects_a_keyless_or_half_applied_authentication_setting(
        string mode, string? endpoint, string[] expectedFailures)
    {
        using var provider = BuildProvider(
            new()
            {
                ["Ai:Safety:Confirm:Storage:Type"] = nameof(AiConfirmTokenStorageType.InMemory),
                ["Ai:Safety:Confirm:Storage:Authentication"] = mode,
                ["Ai:Safety:Confirm:Storage:TableServiceUri"] = endpoint,
            },
            environment: "Development");

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures.Should().BeEquivalentTo(
            expectedFailures, "each rule must fire on its own for the InMemory backend, not just any storage failure");
    }

    [Theory]
    [InlineData(null, " ")]
    [InlineData(null, "\t\r\n")]
    [InlineData("ConnectionString", "   ")]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = SyntheticStorageConnection.LoopbackOnly,
            [AiOptionsValidator.ConfirmStorageTableServiceUriKey] = endpoint,
        };
        if (mode is not null)
            settings[AiOptionsValidator.ConfirmStorageAuthenticationKey] = mode;
        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AiOptionsValidator.ConfirmStorageTableServiceUriKey, StringComparison.Ordinal))
            .Which.Should().Contain("half-applied switch");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_store_uses_its_own_path_when_the_other_has_a_valid_connection_string(bool confirmKeyless)
    {
        const string LegacyAccount = "examplelegacy01";
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:ExampleLegacy"] = SyntheticStorageConnection.LoopbackOnly,
        };
        if (confirmKeyless)
        {
            settings["Ai:Safety:Confirm:Storage:Authentication"] = KeylessMode;
            settings["Ai:Safety:Confirm:Storage:TableServiceUri"] = KeylessEndpoint;
            settings["RateLimit:StorageConnectionName"] = "ExampleLegacy";
        }
        else
        {
            settings["Ai:Safety:Confirm:Storage:ConnectionStringName"] = "ExampleLegacy";
            settings["RateLimit:StorageAuthentication"] = KeylessMode;
            settings["RateLimit:StorageTableServiceUri"] = RateLimitKeylessEndpoint;
        }

        var credentialResolutions = 0;
        using var provider = BuildProvider(
            settings,
            includeRateLimit: true,
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled());
            }));

        var confirmStore = provider.GetRequiredService<IConfirmationTokenStore>();
        var rateLimitStore = provider.GetRequiredService<IRateLimitStore>();
        AccountOf(confirmStore).Should().Be(confirmKeyless ? KeylessAccount : LegacyAccount);
        TableStoreProbe.ClientOf(rateLimitStore).AccountName
            .Should().Be(confirmKeyless ? LegacyAccount : RateLimitKeylessAccount, "the rate-limit store holds its own path's client");
        provider.GetRequiredService<TableServiceClient>().Should().BeSameAs(TableStoreProbe.ClientOf(rateLimitStore));
        TableStoreProbe.ProvisioningOf(confirmStore).Should().Be(
            confirmKeyless ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing);
        TableStoreProbe.ProvisioningOf(rateLimitStore).Should().Be(
            confirmKeyless ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting);
        credentialResolutions.Should().Be(1, "only the keyless store resolves the identity credential");
    }

    [Fact]
    public void Confirm_storage_authentication_rules_run_at_host_startup()
    {
        using var provider = BuildProvider(new() { ["Ai:Safety:Confirm:Storage:Authentication"] = KeylessMode });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().Contain(f => f.StartsWith(AiOptionsValidator.ConfirmStorageTableServiceUriKey, StringComparison.Ordinal));
    }

    private static Task IssueAsync(IConfirmationTokenStore store) => store.IssueAsync(
        callerSubjectHash: "subject-hash",
        toolScope: "test-scope",
        toolName: "test-tool",
        payloadHashSha256: new string('a', 64),
        entityId: null,
        ttl: TimeSpan.FromMinutes(5),
        ct: CancellationToken.None);

    private static void AssertStoreUnavailable(Exception? thrown)
    {
        thrown.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(StoreUnavailableMessage);
        var inner = thrown!.InnerException.Should().BeOfType<RequestFailedException>().Which;
        inner.ErrorCode.Should().Be(TableStorageCredential.TokenUnavailableErrorCode);
        inner.Message.Should().Be(TableStorageCredential.TokenUnavailableMessage);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static void AssertSanitizedLogs(CapturingLoggerProvider logs) => AssertSanitizedLogs(logs.Entries);

    private static void AssertSanitizedLogs(IReadOnlyCollection<string> entries)
    {
        entries.Should().Contain(entry => entry.Contains(TableStorageCredential.TokenUnavailableMessage));
        entries.Should().NotContain(entry => entry.Contains(SyntheticTokenCredential.InertMarker));
    }

    private static string AccountOf(IConfirmationTokenStore store)
    {
        var field = typeof(TableStorageConfirmationTokenStore).GetField("_tableServiceClient", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TableStorageConfirmationTokenStore._tableServiceClient field not found.");
        return ((TableServiceClient)field.GetValue(store.Should().BeOfType<TableStorageConfirmationTokenStore>().Subject)!).AccountName;
    }

    private static string SyntheticConnectionString(string account) =>
        $"DefaultEndpointsProtocol=https;AccountName={account};AccountKey={Convert.ToBase64String(new byte[32])};EndpointSuffix=core.windows.net";

    private const string FallbackConnectionName = "ExampleFallback";

    private static ServiceProvider BuildKeylessProvider(
        SyntheticTokenCredential credential,
        CapturingLoggerProvider logs,
        out RecordingConfigurationSource reads)
    {
        RecordingConfigurationSource? recorded = null;
        var provider = BuildProvider(
            WithFallbackConnection(new()
            {
                ["Ai:Safety:Confirm:Storage:Authentication"] = KeylessMode,
                ["Ai:Safety:Confirm:Storage:TableServiceUri"] = KeylessEndpoint,
            }),
            configure: services =>
            {
                services.AddSingleton(new TableStorageCredential(() => credential));
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            },
            source: values => recorded = new RecordingConfigurationSource(values));
        GiveTheValidatedConfirmStoreAFallbackName(provider);
        reads = recorded!;
        return provider;
    }

    // Loopback-only legacy connections under the default confirm name and a test-specific name.
    private static Dictionary<string, string?> WithFallbackConnection(Dictionary<string, string?> settings)
    {
        settings["ConnectionStrings:AzureStorageConnection"] = SyntheticStorageConnection.LoopbackOnly;
        settings["AzureStorageConnection"] = SyntheticStorageConnection.LoopbackOnly;
        settings["ConnectionStrings:" + FallbackConnectionName] = SyntheticStorageConnection.LoopbackOnly;
        settings[FallbackConnectionName] = SyntheticStorageConnection.LoopbackOnly;
        return settings;
    }

    // Startup rejects a connection name in identity mode, so after validating this gives the
    // validated options the store reads one: a fallback guarded by a configured name would then
    // find a usable loopback-only connection, and the configuration-read spy would show it.
    private static void GiveTheValidatedConfirmStoreAFallbackName(ServiceProvider provider)
    {
        provider.GetRequiredService<IStartupValidator>().Validate();
        provider.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage.ConnectionStringName =
            FallbackConnectionName;
    }

    private static void AssertNoConnectionStringLookups(RecordingConfigurationSource reads) =>
        reads.Keys.Should().Contain(AiOptionsValidator.ConfirmStorageTableServiceUriKey, "the spy must observe the keyless lookups")
            .And.NotContain(key => key.EndsWith("AzureStorageConnection", StringComparison.OrdinalIgnoreCase)
                    || key.EndsWith(FallbackConnectionName, StringComparison.OrdinalIgnoreCase),
                "identity mode must never look up a connection string, even a configured and available one");

    private static ServiceProvider BuildProvider(
        Dictionary<string, string?> settings,
        bool includeRateLimit = false,
        Action<IServiceCollection>? configure = null,
        string environment = "Production",
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Ai:DefaultProvider"] = "Anthropic",
            ["Ai:Providers:Anthropic:Model"] = "claude-sonnet-4-5",
            ["Ai:Providers:Anthropic:ApiKeyEnvVar"] = "ANTHROPIC_API_KEY",
            ["Ai:ProviderCapabilities:Anthropic:0:Model"] = "claude-sonnet-4-5",
            ["Ai:ProviderCapabilities:Anthropic:0:StructuredOutputMode"] =
                nameof(AiStructuredOutputMode.SchemaBoundStructuredOutput),
            ["AiTelemetryRedactor:MerchantHashSecret"] = new string('p', 32),
            ["AiTelemetryRedactor:HmacPrefixLength"] = "12",
            ["Ai:Telemetry:MerchantHashSecret"] = new string('q', 32),
            ["Ai:Safety:Confirm:Storage:Type"] = nameof(AiConfirmTokenStorageType.Azure),
            ["RateLimit:AiTierPolicies:Premium:RequestsPerMinute"] = "60",
            ["RateLimit:AiTierPolicies:Premium:RequestsPerHour"] = "1000",
        };
        foreach (var (key, value) in settings)
            values[key] = value;

        var builder = new ConfigurationBuilder();
        if (source is null)
            builder.AddInMemoryCollection(values);
        else
            builder.Add(source(values));
        var configuration = builder.Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(environment));
        services.AddLogging();
        configure?.Invoke(services);
        var testCredential = TestCredentialRegistration.Find(services);
        services.AddRajFinancialAi(configuration);
        if (includeRateLimit)
            services.AddRajFinancialRateLimit(configuration);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        return services.BuildServiceProvider();
    }

    // The store only tags Activity.Current. A private Activity (not from any ActivitySource, so
    // no listener of other tests can observe it) on a fresh trace carries those tags.
    private static async Task<(Exception? Thrown, Activity Activity)> CaptureAsync(Func<Task> action)
    {
        using var activity = new Activity("AB674.ConfirmTokenStoreAuthenticationTests");
        activity.SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        activity.Start();
        Exception? thrown = null;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        return (thrown, activity);
    }
}
