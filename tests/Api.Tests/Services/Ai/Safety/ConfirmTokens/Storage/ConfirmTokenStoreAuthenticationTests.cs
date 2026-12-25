using System.Diagnostics;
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
    private const string KeylessAccount = SyntheticTableEndpoints.ConfirmAccount;
    private const string KeylessEndpoint = SyntheticTableEndpoints.Confirm;
    private const string RateLimitKeylessAccount = SyntheticTableEndpoints.RateLimitAccount;
    private const string RateLimitKeylessEndpoint = SyntheticTableEndpoints.RateLimit;
    private const string DevelopmentStorage = SyntheticStorageConnection.DevelopmentStorage;
    private const string KeylessMode = StorageAuthenticationModes.SystemAssignedManagedIdentity;
    private const string ConnectionStringMode = StorageAuthenticationModes.ConnectionString;
    private const string RequestFailedReason = TableStoreFailures.RequestFailedReason;
    private const string StorageScope = TableStorageCredential.StorageScope;
    private const string StoreUnavailableMessage = TableStoreFailures.ConfirmStoreUnavailableMessage;
    private const string RawToken = SyntheticStoreInputs.RawToken;
    private const string SubjectHash = SyntheticStoreInputs.SubjectHash;
    private const string NotRetriedPerOperation = "the sanitized token failure is not retried per operation";
    private const string CompletedResultJson = "{}";
    private const string AuthenticationKey = StorageConfigurationKeys.ConfirmAuthentication;
    private const string TableServiceUriKey = StorageConfigurationKeys.ConfirmTableServiceUri;
    private const string ConnectionStringNameKey = StorageConfigurationKeys.ConfirmConnectionStringName;
    private const string StorageTypeKey = StorageConfigurationKeys.ConfirmStorageType;

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new()
            {
                [ConnectionStringNameKey] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            },
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker());
            }));

        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        AccountOf(store).Should().Be(SyntheticStorageConnection.DevelopmentStorageAccount);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.CreateIfMissing,
            TableStoreProbe.LegacyCreatesMissingTable);
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = SyntheticStorageConnection.UniqueName("AB674_CT_LOOKUP_");
        try
        {
            const string FromConnectionStrings = "examplecfcs01";
            const string FromTopLevel = "examplecftop01";
            const string FromEnvironment = "examplecfenv01";
            Environment.SetEnvironmentVariable(name, SyntheticStorageConnection.PublicCloud(FromEnvironment));

            AccountFor(new() { [StorageConfigurationKeys.ConnectionString(name)] = SyntheticStorageConnection.PublicCloud(FromConnectionStrings), [name] = SyntheticStorageConnection.PublicCloud(FromTopLevel) })
                .Should().Be(FromConnectionStrings);
            AccountFor(new() { [name] = SyntheticStorageConnection.PublicCloud(FromTopLevel) })
                .Should().Be(FromTopLevel);
            AccountFor([]).Should().Be(FromEnvironment);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        string AccountFor(Dictionary<string, string?> settings)
        {
            settings[ConnectionStringNameKey] = name;
            using var provider = BuildProvider(settings);
            return AccountOf(provider.GetRequiredService<IConfirmationTokenStore>());
        }
    }

    // The synthetic credential's factory counts the identity clients it creates, so a regression that made
    // resolution eager is seen here without any test reaching an identity endpoint.
    [Fact]
    public void Keyless_store_resolution_creates_no_identity_client_and_calls_no_registered_TokenCredential()
    {
        var sentinel = SyntheticTokenCredential.NeverCalled();
        var identityClientsCreated = 0;
        using var provider = BuildProvider(
            new()
            {
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
            },
            configure: services => services
                .AddSingleton<TokenCredential>(sentinel)
                .AddSingleton(new TableStorageCredential(() =>
                {
                    Interlocked.Increment(ref identityClientsCreated);
                    return SyntheticTokenCredential.NeverCalled();
                })));

        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        AccountOf(store).Should().Be(KeylessAccount);
        identityClientsCreated.Should().Be(0, "resolving the keyless store must not create the identity client");
        sentinel.Calls.Should().Be(0);
    }

    // The production registration is checked from its descriptor, without building a provider, so this test
    // never runs the production identity factory.
    [Fact]
    public void Keyless_production_default_binds_CreateSystemAssigned_without_running_it()
    {
        var services = BuildServices(new()
        {
            [AuthenticationKey] = KeylessMode,
            [TableServiceUriKey] = KeylessEndpoint,
        });

        TestCredentialRegistration.AssertProductionDefaultBindsCreateSystemAssigned(services);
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

        var (thrown, activity) = await CaptureAsync(() => SyntheticConfirmRequests.IssueAsync(store));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        credential.Calls.Should().Be(1, NotRetriedPerOperation);
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == StorageScope);
        activity.StatusDescription.Should().Be(RequestFailedReason,
            "identity mode must skip CreateIfNotExists, so the first failure is the entity write, not table init");
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KeylessAccount);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_claim_fails_closed_with_the_sanitized_storage_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var (thrown, activity) = await CaptureAsync(
            () => SyntheticConfirmRequests.ClaimAsync(store));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        credential.Calls.Should().Be(1, NotRetriedPerOperation);
        activity.StatusDescription.Should().Be(RequestFailedReason);
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KeylessAccount);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_complete_fails_closed_with_the_sanitized_storage_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var (thrown, activity) = await CaptureAsync(
            () => store.CompleteAsync(RawToken, SubjectHash, CompletedResultJson, CancellationToken.None));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        activity.StatusDescription.Should().Be(RequestFailedReason);
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KeylessAccount);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_abandon_and_cleanup_stay_best_effort_and_log_only_the_sanitized_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var abandon = () => store.AbandonAsync(RawToken, SubjectHash, CancellationToken.None);
        var cleanup = () => store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        await abandon.Should().NotThrowAsync();
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
        var callsBeforeCleanup = credential.Calls;
        var entriesBeforeCleanup = logs.Entries.Count;
        var exceptionsBeforeCleanup = logs.Exceptions.Count;

        (await cleanup.Should().NotThrowAsync()).Which.Should().Be(0);

        credential.Calls.Should().BeGreaterThan(callsBeforeCleanup, "cleanup must reach storage itself");
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(
            logs.Entries.Skip(entriesBeforeCleanup).ToList(),
            logs.Exceptions.Skip(exceptionsBeforeCleanup).ToList());
        AssertNoConnectionStringLookups(reads);
    }

    [Fact]
    public async Task Keyless_confirm_store_with_connection_string_rate_limit_keeps_each_store_on_its_own_path()
    {
        var missingRateLimitConnection = SyntheticStorageConnection.UniqueName("AB674_RL_MISSING_");
        var credentialResolutions = 0;
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? recorded = null;
        using var provider = BuildProvider(
            WithFallbackConnection(new()
            {
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
                [StorageConfigurationKeys.RateLimitConnectionName] = missingRateLimitConnection,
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
        var (thrown, _) = await CaptureAsync(() => SyntheticConfirmRequests.IssueAsync(store));

        AccountOf(store).Should().Be(KeylessAccount);
        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(recorded!);
        credential.Calls.Should().BeGreaterThan(0, "the confirm store authenticates with the identity credential");
        credentialResolutions.Should().Be(1);
        rateLimitClient.Should().Throw<InvalidOperationException>()
            .WithMessage($"Rate-limit storage connection '{missingRateLimitConnection}' is not configured.*");
    }

    [Fact]
    public void Keyless_rate_limit_with_connection_string_confirm_store_keeps_each_store_on_its_own_path()
    {
        var missingConfirmConnection = SyntheticStorageConnection.UniqueName("AB674_CT_MISSING_");
        using var provider = BuildProvider(
            // The deployed name and the rate-limit default hold loopback-only connections, so a confirm store that
            // fell back to either would resolve instead of failing.
            SyntheticStorageConnection.WithLoopbackShadows(new()
            {
                [ConnectionStringNameKey] = missingConfirmConnection,
                [StorageConfigurationKeys.RateLimitAuthentication] = KeylessMode,
                [StorageConfigurationKeys.RateLimitTableServiceUri] = RateLimitKeylessEndpoint,
            }),
            includeRateLimit: true,
            configure: services => services.AddSingleton(
                new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var rateLimitClient = provider.GetRequiredService<TableServiceClient>();
        var confirmStore = () => provider.GetRequiredService<IConfirmationTokenStore>();

        rateLimitClient.AccountName.Should().Be(RateLimitKeylessAccount);
        confirmStore.Should().Throw<InvalidOperationException>()
            .WithMessage($"AI confirmation-token storage connection '{missingConfirmConnection}' is not configured.*");
    }

    [Fact]
    public void Undefined_authentication_value_is_rejected_through_registration_without_echoing_it()
    {
        using var provider = BuildProvider(new() { [AuthenticationKey] = StorageAuthenticationModes.UndefinedNumberText });

        var act = () => provider.GetRequiredService<IOptions<AiOptions>>().Value;

        var failure = act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal)).Which;
        failure.Should().Contain(StorageValidationMessages.NotADefinedValue).And.NotContain(StorageAuthenticationModes.UndefinedNumberText);
    }

    [Fact]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it()
    {
        using var provider = BuildProvider(new()
        {
            [AuthenticationKey] = SyntheticTableEndpoints.SasSignatureParameter + SyntheticTokenCredential.InertMarker,
        });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(SyntheticTableEndpoints.SasSignatureParameter);
    }

    // Only an absent setting means ConnectionString; an explicit blank or malformed selector fails
    // startup for every backend instead of silently selecting the connection string.
    [Theory]
    [InlineData("", nameof(AiConfirmTokenStorageType.Azure), StubHostEnvironment.Production)]
    [InlineData(WhiteSpaceValues.Spaces, nameof(AiConfirmTokenStorageType.Azure), StubHostEnvironment.Production)]
    [InlineData(StorageAuthenticationModes.NumberWithTrailingNul, nameof(AiConfirmTokenStorageType.Azure), StubHostEnvironment.Production)]
    [InlineData("", nameof(AiConfirmTokenStorageType.InMemory), StubHostEnvironment.Development)]
    [InlineData(SyntheticTokenCredential.InertMarker, nameof(AiConfirmTokenStorageType.InMemory), StubHostEnvironment.Development)]
    public void Explicit_blank_or_malformed_authentication_fails_startup_validation(
        string value, string storageType, string environment)
    {
        using var provider = BuildProvider(
            new()
            {
                [StorageTypeKey] = storageType,
                [AuthenticationKey] = value,
                [ConnectionStringNameKey] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            },
            environment: environment);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    // The binder does not call the converter for an explicit null or a section with child keys,
    // so these shapes are detected separately and rejected like any other malformed selector.
    [Theory]
    [InlineData(SelectorShape.ExplicitNull)]
    [InlineData(SelectorShape.ChildKeysOnly)]
    [InlineData(SelectorShape.ValueWithChildKeys)]
    public void Explicit_null_or_object_shaped_authentication_fails_startup_validation(SelectorShape shape)
    {
        const string key = AuthenticationKey;
        var settings = new Dictionary<string, string?>
        {
            [ConnectionStringNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
        };
        SelectorShapeSettings.Apply(settings, key, shape);

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(key, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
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
        const string key = TableServiceUriKey;
        var settings = new Dictionary<string, string?>
        {
            [ConnectionStringNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            [key + StorageConfigurationKeys.ValueChildSuffix] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AuthenticationKey] = KeylessMode;
        if (withValue)
            settings[key] = KeylessEndpoint;

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            key + StorageValidationMessages.SectionShapedSuffix);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(KeylessAccount);
    }

    private const string KeylessSetting =
        $"{AuthenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)}";

    private const string KeylessInDevelopmentFailure =
        KeylessSetting +
        $" is not supported in Development; use {nameof(TableStorageAuthentication.ConnectionString)} (Azurite) locally.";

    private const string InvalidEndpointFailure =
        $"{TableServiceUriKey} {TableStorageEndpointRules.InvalidEndpointMessage}";

    private const string HalfAppliedSwitchFailure =
        $"{TableServiceUriKey} must not be set unless " +
        KeylessSetting +
        $" (prevents a {StorageValidationMessages.HalfAppliedSwitch}). {StorageValidationMessages.ValueNotShown}";

    [Theory]
    [InlineData(KeylessMode, null, new[] { KeylessInDevelopmentFailure, InvalidEndpointFailure })]
    [InlineData(ConnectionStringMode, KeylessEndpoint, new[] { HalfAppliedSwitchFailure })]
    [InlineData(ConnectionStringMode, WhiteSpaceValues.Spaces, new[] { HalfAppliedSwitchFailure })]
    public void InMemory_backend_still_rejects_a_keyless_or_half_applied_authentication_setting(
        string mode, string? endpoint, string[] expectedFailures)
    {
        using var provider = BuildProvider(
            new()
            {
                [StorageTypeKey] = nameof(AiConfirmTokenStorageType.InMemory),
                [AuthenticationKey] = mode,
                [TableServiceUriKey] = endpoint,
            },
            environment: StubHostEnvironment.Development);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures.Should().BeEquivalentTo(
            expectedFailures, "each rule must fire on its own for the InMemory backend, not just any storage failure");
    }

    [Theory]
    [InlineData(null, WhiteSpaceValues.Space)]
    [InlineData(null, WhiteSpaceValues.TabAndLineBreaks)]
    [InlineData(ConnectionStringMode, WhiteSpaceValues.Spaces)]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            [ConnectionStringNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
            [TableServiceUriKey] = endpoint,
        };
        if (mode is not null)
            settings[AuthenticationKey] = mode;
        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.HalfAppliedSwitch);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_store_uses_its_own_path_when_the_other_has_a_valid_connection_string(bool confirmKeyless)
    {
        const string LegacyAccount = SyntheticStorageConnection.LoopbackOnlyAccount;
        const string LegacyConnectionName = SyntheticStorageConnection.ExampleLegacyName;
        var settings = new Dictionary<string, string?>
        {
            [StorageConfigurationKeys.ConnectionString(LegacyConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
        };
        if (confirmKeyless)
        {
            settings[AuthenticationKey] = KeylessMode;
            settings[TableServiceUriKey] = KeylessEndpoint;
            settings[StorageConfigurationKeys.RateLimitConnectionName] = LegacyConnectionName;
        }
        else
        {
            settings[ConnectionStringNameKey] = LegacyConnectionName;
            settings[StorageConfigurationKeys.RateLimitAuthentication] = KeylessMode;
            settings[StorageConfigurationKeys.RateLimitTableServiceUri] = RateLimitKeylessEndpoint;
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
        using var provider = BuildProvider(new() { [AuthenticationKey] = KeylessMode });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }


    private static void AssertStoreUnavailable(Exception? thrown)
    {
        thrown.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(StoreUnavailableMessage);
        var inner = thrown!.InnerException.Should().BeOfType<RequestFailedException>().Which;
        inner.Status.Should().Be(SanitizedTokenFailure.UnauthorizedStatus);
        inner.ErrorCode.Should().Be(TableStorageCredential.TokenUnavailableErrorCode);
        inner.Message.Should().Be(TableStorageCredential.TokenUnavailableMessage);
        inner.InnerException.Should().BeNull("the sanitized failure carries no original exception");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static string AccountOf(IConfirmationTokenStore store) =>
        TableStoreProbe.ClientOf(store.Should().BeOfType<TableStorageConfirmationTokenStore>().Subject).AccountName;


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
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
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

    // Loopback-only legacy connections under a test-specific name, the deployed name and the rate-limit default.
    private static Dictionary<string, string?> WithFallbackConnection(Dictionary<string, string?> settings) =>
        SyntheticStorageConnection.WithLoopbackShadows(settings, FallbackConnectionName);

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
        reads.AssertNoConnectionStringLookups(TableServiceUriKey, SyntheticStorageConnection.ShadowedNames(FallbackConnectionName));

    private static ServiceProvider BuildProvider(
        Dictionary<string, string?> settings,
        bool includeRateLimit = false,
        Action<IServiceCollection>? configure = null,
        string environment = StubHostEnvironment.Production,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null) =>
        BuildServices(settings, includeRateLimit, configure, environment, source).BuildServiceProvider();

    private static ServiceCollection BuildServices(
        Dictionary<string, string?> settings,
        bool includeRateLimit = false,
        Action<IServiceCollection>? configure = null,
        string environment = StubHostEnvironment.Production,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null)
    {
        var values = new Dictionary<string, string?>(RequiredRateLimitSettings.PremiumAiTierPolicy)
        {
            [StorageTypeKey] = nameof(AiConfirmTokenStorageType.Azure),
        };
        foreach (var (key, value) in RequiredAiSettings.AnthropicProvider)
            values[key] = value;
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
        return services;
    }

    // The store only tags Activity.Current. A private Activity (not from any ActivitySource, so
    // no listener of other tests can observe it) on a fresh trace carries those tags.
    private static async Task<(Exception? Thrown, Activity Activity)> CaptureAsync(Func<Task> action)
    {
        using var activity = new Activity("AB674.ConfirmTokenStoreAuthenticationTests");
        activity.SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        activity.Start();
        var thrown = await Record.ExceptionAsync(action);
        return (thrown, activity);
    }
}
