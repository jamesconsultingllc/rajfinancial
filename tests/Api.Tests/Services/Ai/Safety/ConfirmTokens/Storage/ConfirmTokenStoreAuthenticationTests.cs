using System.Diagnostics;
using System.Globalization;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class ConfirmTokenStoreAuthenticationTests : IDisposable
{
    private const string KEYLESS_ACCOUNT = SyntheticTableEndpoints.ConfirmAccount;
    private const string KEYLESS_ENDPOINT = SyntheticTableEndpoints.Confirm;
    private const string RATE_LIMIT_KEYLESS_ACCOUNT = SyntheticTableEndpoints.RateLimitAccount;
    private const string RATE_LIMIT_KEYLESS_ENDPOINT = SyntheticTableEndpoints.RateLimit;
    private const string DEVELOPMENT_STORAGE = SyntheticStorageConnection.DevelopmentStorage;
    private const string KEYLESS_MODE = StorageAuthenticationModes.SystemAssignedManagedIdentity;
    private const string CONNECTION_STRING_MODE = StorageAuthenticationModes.ConnectionString;
    private const string REQUEST_FAILED_REASON = TableStoreFailures.RequestFailedReason;
    private const string STORAGE_SCOPE = TableStorageCredential.StorageScope;
    private const string STORE_UNAVAILABLE_MESSAGE = TableStoreFailures.ConfirmStoreUnavailableMessage;
    private const string RAW_TOKEN = SyntheticStoreInputs.RawToken;
    private const string SUBJECT_HASH = SyntheticStoreInputs.SubjectHash;
    private const string NOT_RETRIED_PER_OPERATION = "the sanitized token failure is not retried per operation";
    private const string COMPLETED_RESULT_JSON = "{}";
    private const string AUTHENTICATION_KEY = StorageConfigurationKeys.ConfirmAuthentication;
    private const string TABLE_SERVICE_URI_KEY = StorageConfigurationKeys.ConfirmTableServiceUri;
    private const string CONNECTION_STRING_NAME_KEY = StorageConfigurationKeys.ConfirmConnectionStringName;
    private const string STORAGE_TYPE_KEY = StorageConfigurationKeys.ConfirmStorageType;

    // The keyless paths here need the workload-identity token-file variable unset, whatever the runner sets.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new()
            {
                [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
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
        TableStoreProbe.BoundTableNameOf(store).Should().BeNull(TableStoreProbe.LegacyReadsTableNameAtFirstUse);
        credentialResolutions.Should().Be(0);
    }

    // ActivatorUtilities.CreateInstance resolves an omitted optional constructor parameter from DI before using its
    // default, so the composition passes the table name explicitly on both paths: a string registered in DI never
    // becomes it (the connection-string store would refuse to construct with one).
    [Fact]
    public void A_string_registered_in_DI_never_becomes_the_store_table_name()
    {
        using var legacyProvider = BuildProvider(
            new()
            {
                [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            },
            configure: services => services.AddSingleton(SyntheticTableNames.RegisteredStringService));

        var legacy = legacyProvider.GetRequiredService<IConfirmationTokenStore>();

        TableStoreProbe.ProvisioningOf(legacy).Should().Be(TableProvisioning.CreateIfMissing,
            TableStoreProbe.LegacyCreatesMissingTable);
        TableStoreProbe.BoundTableNameOf(legacy).Should().BeNull(TableStoreProbe.LegacyReadsTableNameAtFirstUse);

        using var keylessProvider = BuildKeylessProvider(
            SyntheticTokenCredential.NeverCalled(),
            new CapturingLoggerProvider(),
            out _,
            alsoRegister: services => services.AddSingleton(SyntheticTableNames.RegisteredStringService));

        TableStoreProbe.BoundTableNameOf(keylessProvider.GetRequiredService<IConfirmationTokenStore>())
            .Should().Be(SyntheticTableNames.Initial);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = SyntheticStorageConnection.UniqueName("AB674_CT_LOOKUP_");
        try
        {
            const string fromConnectionStrings = "examplecfcs01";
            const string fromTopLevel = "examplecftop01";
            const string fromEnvironment = "examplecfenv01";
            Environment.SetEnvironmentVariable(name, SyntheticStorageConnection.PublicCloud(fromEnvironment));

            AccountFor(new() { [StorageConfigurationKeys.ConnectionString(name)] = SyntheticStorageConnection.PublicCloud(fromConnectionStrings), [name] = SyntheticStorageConnection.PublicCloud(fromTopLevel) })
                .Should().Be(fromConnectionStrings);
            AccountFor(new() { [name] = SyntheticStorageConnection.PublicCloud(fromTopLevel) })
                .Should().Be(fromTopLevel);
            AccountFor([]).Should().Be(fromEnvironment);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        string AccountFor(Dictionary<string, string?> settings)
        {
            settings[CONNECTION_STRING_NAME_KEY] = name;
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
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
            },
            configure: services => services
                .AddSingleton<TokenCredential>(sentinel)
                .AddSingleton(new TableStorageCredential(() =>
                {
                    Interlocked.Increment(ref identityClientsCreated);
                    return SyntheticTokenCredential.NeverCalled();
                })));

        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        AccountOf(store).Should().Be(KEYLESS_ACCOUNT);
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
            [AUTHENTICATION_KEY] = KEYLESS_MODE,
            [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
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
        credential.Calls.Should().Be(1, NOT_RETRIED_PER_OPERATION);
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == STORAGE_SCOPE);
        activity.StatusDescription.Should().Be(REQUEST_FAILED_REASON,
            "identity mode must skip CreateIfNotExists, so the first failure is the entity write, not table init");
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KEYLESS_ACCOUNT);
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
        credential.Calls.Should().Be(1, NOT_RETRIED_PER_OPERATION);
        activity.StatusDescription.Should().Be(REQUEST_FAILED_REASON);
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KEYLESS_ACCOUNT);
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
            () => store.CompleteAsync(RAW_TOKEN, SUBJECT_HASH, COMPLETED_RESULT_JSON, CancellationToken.None));

        AssertStoreUnavailable(thrown);
        AssertNoConnectionStringLookups(reads);
        activity.StatusDescription.Should().Be(REQUEST_FAILED_REASON);
        activity.GetTagItem(AiSafetyTelemetry.TagErrorType).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KEYLESS_ACCOUNT);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_abandon_and_cleanup_stay_best_effort_and_log_only_the_sanitized_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs, out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        var abandon = () => store.AbandonAsync(RAW_TOKEN, SUBJECT_HASH, CancellationToken.None);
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
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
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
        var rateLimitClient = provider.Invoking(p => p.GetRequiredService<TableServiceClient>());
        var (thrown, _) = await CaptureAsync(() => SyntheticConfirmRequests.IssueAsync(store));

        AccountOf(store).Should().Be(KEYLESS_ACCOUNT);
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
                [CONNECTION_STRING_NAME_KEY] = missingConfirmConnection,
                [StorageConfigurationKeys.RateLimitAuthentication] = KEYLESS_MODE,
                [StorageConfigurationKeys.RateLimitTableServiceUri] = RATE_LIMIT_KEYLESS_ENDPOINT,
            }),
            includeRateLimit: true,
            configure: services => services.AddSingleton(
                new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var rateLimitClient = provider.GetRequiredService<TableServiceClient>();
        var confirmStore = provider.Invoking(p => p.GetRequiredService<IConfirmationTokenStore>());

        rateLimitClient.AccountName.Should().Be(RATE_LIMIT_KEYLESS_ACCOUNT);
        confirmStore.Should().Throw<InvalidOperationException>()
            .WithMessage($"AI confirmation-token storage connection '{missingConfirmConnection}' is not configured.*");
    }

    [Fact]
    public void Undefined_authentication_value_is_rejected_through_registration_without_echoing_it()
    {
        using var provider = BuildProvider(new() { [AUTHENTICATION_KEY] = StorageAuthenticationModes.UndefinedNumberText });

        var act = provider.Invoking(p => p.GetRequiredService<IOptions<AiOptions>>().Value);

        var failure = act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal)).Which;
        failure.Should().Contain(StorageValidationMessages.NotADefinedValue).And.NotContain(StorageAuthenticationModes.UndefinedNumberText);
    }

    [Fact]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it()
    {
        using var provider = BuildProvider(new()
        {
            [AUTHENTICATION_KEY] = SyntheticTableEndpoints.SasSignatureParameter + SyntheticTokenCredential.InertMarker,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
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
                [STORAGE_TYPE_KEY] = storageType,
                [AUTHENTICATION_KEY] = value,
                [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            },
            environment: environment);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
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
        const string key = AUTHENTICATION_KEY;
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
        };
        SelectorShapeSettings.Apply(settings, key, shape);

        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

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
        const string key = TABLE_SERVICE_URI_KEY;
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            [key + StorageConfigurationKeys.ValueChildSuffix] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AUTHENTICATION_KEY] = KEYLESS_MODE;
        if (withValue)
            settings[key] = KEYLESS_ENDPOINT;

        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            key + StorageValidationMessages.SectionShapedSuffix);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(KEYLESS_ACCOUNT);
    }

    private const string KEYLESS_SETTING =
        $"{AUTHENTICATION_KEY}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)}";

    private const string KEYLESS_IN_DEVELOPMENT_FAILURE =
        KEYLESS_SETTING +
        $" is not supported in Development; use {nameof(TableStorageAuthentication.ConnectionString)} (Azurite) locally.";

    private const string INVALID_ENDPOINT_FAILURE =
        $"{TABLE_SERVICE_URI_KEY} {TableStorageEndpointRules.InvalidEndpointMessage}";

    private const string HALF_APPLIED_SWITCH_FAILURE =
        $"{TABLE_SERVICE_URI_KEY} must not be set unless " +
        KEYLESS_SETTING +
        $" (prevents a {StorageValidationMessages.HalfAppliedSwitch}). {StorageValidationMessages.ValueNotShown}";

    [Theory]
    [InlineData(KEYLESS_MODE, null, new[] { KEYLESS_IN_DEVELOPMENT_FAILURE, INVALID_ENDPOINT_FAILURE })]
    [InlineData(CONNECTION_STRING_MODE, KEYLESS_ENDPOINT, new[] { HALF_APPLIED_SWITCH_FAILURE })]
    [InlineData(CONNECTION_STRING_MODE, WhiteSpaceValues.Spaces, new[] { HALF_APPLIED_SWITCH_FAILURE })]
    public void InMemory_backend_still_rejects_a_keyless_or_half_applied_authentication_setting(
        string mode, string? endpoint, string[] expectedFailures)
    {
        using var provider = BuildProvider(
            new()
            {
                [STORAGE_TYPE_KEY] = nameof(AiConfirmTokenStorageType.InMemory),
                [AUTHENTICATION_KEY] = mode,
                [TABLE_SERVICE_URI_KEY] = endpoint,
            },
            environment: StubHostEnvironment.Development);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>().Which.Failures.Should().BeEquivalentTo(
            expectedFailures, "each rule must fire on its own for the InMemory backend, not just any storage failure");
    }

    [Theory]
    [InlineData(null, WhiteSpaceValues.Space)]
    [InlineData(null, WhiteSpaceValues.TabAndLineBreaks)]
    [InlineData(CONNECTION_STRING_MODE, WhiteSpaceValues.Spaces)]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_STRING_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
            [TABLE_SERVICE_URI_KEY] = endpoint,
        };
        if (mode is not null)
            settings[AUTHENTICATION_KEY] = mode;
        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.HalfAppliedSwitch);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_store_uses_its_own_path_when_the_other_has_a_valid_connection_string(bool confirmKeyless)
    {
        const string legacyAccount = SyntheticStorageConnection.LoopbackOnlyAccount;
        const string legacyConnectionName = SyntheticStorageConnection.ExampleLegacyName;
        var settings = new Dictionary<string, string?>
        {
            [StorageConfigurationKeys.ConnectionString(legacyConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
        };
        if (confirmKeyless)
        {
            settings[AUTHENTICATION_KEY] = KEYLESS_MODE;
            settings[TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT;
            settings[StorageConfigurationKeys.RateLimitConnectionName] = legacyConnectionName;
        }
        else
        {
            settings[CONNECTION_STRING_NAME_KEY] = legacyConnectionName;
            settings[StorageConfigurationKeys.RateLimitAuthentication] = KEYLESS_MODE;
            settings[StorageConfigurationKeys.RateLimitTableServiceUri] = RATE_LIMIT_KEYLESS_ENDPOINT;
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
        AccountOf(confirmStore).Should().Be(confirmKeyless ? KEYLESS_ACCOUNT : legacyAccount);
        TableStoreProbe.ClientOf(rateLimitStore).AccountName
            .Should().Be(confirmKeyless ? legacyAccount : RATE_LIMIT_KEYLESS_ACCOUNT, "the rate-limit store holds its own path's client");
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
        using var provider = BuildProvider(new() { [AUTHENTICATION_KEY] = KEYLESS_MODE });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
    }

    // AB#674 D2 B: the AI options validator reads the token-file variable once, when the options system creates it, and
    // IOptions<T> validates with that same singleton, so its separate first validation after the variable appears
    // still passes. A validator created again for IOptions<T> would read the variable then and reject.
    [Fact]
    public void A_first_IOptions_read_after_the_variable_appears_reuses_the_startup_check()
    {
        using var provider = BuildKeylessProvider(SyntheticTokenCredential.NeverCalled(), new CapturingLoggerProvider(), out _);
        provider.GetRequiredService<IStartupValidator>().Validate();
        tokenFile.Set(KeylessCredentialInputs.TokenFilePath);

        provider.GetRequiredService<IOptions<AiOptions>>().Value.Safety.Confirm.Storage.Authentication
            .Should().Be(TableStorageAuthentication.SystemAssignedManagedIdentity);
    }

    // AB#674 B1: the keyless client and its table name come from the one validated read that builds the store. A
    // reload before first use, to another endpoint and table or to the connection-string path, changes neither, and
    // the store still never looks up a connection string.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_keyless_store_keeps_the_endpoint_and_table_it_was_built_with_across_a_reload_before_first_use(
        bool switchToConnectionString)
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider(), out var reads);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();

        ReloadTarget(provider, switchToConnectionString);
        var (thrown, _) = await CaptureAsync(() => SyntheticConfirmRequests.IssueAsync(store));

        AssertStoreUnavailable(thrown);
        AssertFirstUseTable(store, KEYLESS_ACCOUNT, SyntheticTableNames.Initial);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.RequireExisting);
        credential.Calls.Should().BeGreaterThan(0, "the failure must come from the identity path");
        AssertNoConnectionStringLookups(reads);
    }

    [Fact]
    public async Task A_keyless_store_first_resolved_after_a_reload_uses_the_reloaded_endpoint_and_table()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider(), out var reads);

        ReloadTarget(provider, switchToConnectionString: false);
        // The reload replaced the validated options that carried the fallback name; give the new ones one too.
        KeylessConfirmFallback.Name(provider, FALLBACK_CONNECTION_NAME);
        var store = provider.GetRequiredService<IConfirmationTokenStore>();
        var (thrown, _) = await CaptureAsync(() => SyntheticConfirmRequests.IssueAsync(store));

        AssertStoreUnavailable(thrown);
        AssertFirstUseTable(store, SyntheticTableEndpoints.ExampleAccount, SyntheticTableNames.Reloaded);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.RequireExisting);
        credential.Calls.Should().BeGreaterThan(0, "the failure must come from the identity path");
        AssertNoConnectionStringLookups(reads);
    }

    // An authentication value that matches no mode after validation (a later change to the validated value) fails
    // closed: no store, no connection-string lookup and no token request, and the message names the setting but not
    // the value.
    [Fact]
    public void An_unrecognized_authentication_value_after_validation_fails_closed()
    {
        var credential = SyntheticTokenCredential.NeverCalled();
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider(), out var reads);
        provider.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage.Authentication =
            TableStorageAuthenticationConverter.Unrecognized;

        var act = provider.Invoking(p => p.GetRequiredService<IConfirmationTokenStore>());

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(AUTHENTICATION_KEY)
            .And.NotContain(((int)TableStorageAuthenticationConverter.Unrecognized).ToString(CultureInfo.InvariantCulture));
        credential.Calls.Should().Be(0);
        AssertNoConnectionStringLookups(reads);
    }

    // The Azure table-name check's $ also matches before a final line feed, and Azure reserves the name "tables" in any
    // letter case. A keyless store keeps the name it was given, so its name must follow every rule through its last
    // character, and the rejection is one fixed text; the connection-string check is unchanged from develop.
    [Theory]
    [InlineData(KEYLESS_MODE, SyntheticTableNames.EndingInLineFeed, true)]
    [InlineData(CONNECTION_STRING_MODE, SyntheticTableNames.EndingInLineFeed, false)]
    [InlineData(KEYLESS_MODE, SyntheticTableNames.Reserved, true)]
    [InlineData(KEYLESS_MODE, SyntheticTableNames.ReservedOtherCase, true)]
    [InlineData(CONNECTION_STRING_MODE, SyntheticTableNames.Reserved, false)]
    public void A_table_name_the_legacy_check_accepts_but_Azure_rejects_fails_only_in_keyless_mode(
        string authentication, string tableName, bool rejected)
    {
        var keyless = authentication == KEYLESS_MODE;
        using var provider = BuildProvider(new()
        {
            [AUTHENTICATION_KEY] = authentication,
            [TABLE_SERVICE_URI_KEY] = keyless ? KEYLESS_ENDPOINT : null,
            [CONNECTION_STRING_NAME_KEY] = keyless ? null : SyntheticStorageConnection.DeployedConnectionName,
            [TABLE_NAME_KEY] = tableName,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        if (rejected)
            act.Should().Throw<OptionsValidationException>().Which.Failures.Should()
                .Equal(TABLE_NAME_KEY + " " + StorageValidationMessages.KeylessTableNameRule);
        else
            act.Should().NotThrow();
    }

    private const string TABLE_NAME_KEY = StorageConfigurationKeys.ConfirmTableName;

    // Reloads another keyless endpoint and table, or a switch to the connection-string path (naming the loopback-only
    // fallback connection) with another table, and checks that the options monitor validated and applied it.
    private static void ReloadTarget(IServiceProvider provider, bool switchToConnectionString)
    {
        var configuration = provider.GetRequiredService<IConfiguration>();
        if (switchToConnectionString)
            ConfigurationReload.Apply(
                configuration,
                (AUTHENTICATION_KEY, CONNECTION_STRING_MODE),
                (TABLE_SERVICE_URI_KEY, null),
                (CONNECTION_STRING_NAME_KEY, FALLBACK_CONNECTION_NAME),
                (TABLE_NAME_KEY, SyntheticTableNames.Reloaded));
        else
            ConfigurationReload.Apply(
                configuration,
                (TABLE_SERVICE_URI_KEY, SyntheticTableEndpoints.Example),
                (TABLE_NAME_KEY, SyntheticTableNames.Reloaded));

        var reloaded = provider.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage;
        reloaded.TableName.Should().Be(SyntheticTableNames.Reloaded, "the reload must have been validated and applied");
        reloaded.Authentication.Should().Be(switchToConnectionString
            ? TableStorageAuthentication.ConnectionString
            : TableStorageAuthentication.SystemAssignedManagedIdentity);
    }

    private static void AssertFirstUseTable(IConfirmationTokenStore store, string account, string table)
    {
        var tableClient = TableStoreProbe.TableOf(store);
        tableClient.Should().NotBeNull("first use caches the table client before its first request");
        tableClient!.AccountName.Should().Be(account);
        tableClient.Name.Should().Be(table);
    }

    private static void AssertStoreUnavailable(Exception? thrown)
    {
        thrown.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(STORE_UNAVAILABLE_MESSAGE);
        var inner = thrown.InnerException.Should().BeOfType<RequestFailedException>().Which;
        inner.Status.Should().Be(SanitizedTokenFailure.UnauthorizedStatus);
        inner.ErrorCode.Should().Be(TableStoreFailures.TokenUnavailableErrorCode);
        inner.Message.Should().Be(TableStoreFailures.TokenUnavailableMessage);
        inner.InnerException.Should().BeNull("the sanitized failure carries no original exception");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static string AccountOf(IConfirmationTokenStore store) =>
        TableStoreProbe.ClientOf(store.Should().BeOfType<TableStorageConfirmationTokenStore>().Subject).AccountName;

    private const string FALLBACK_CONNECTION_NAME = "ExampleFallback";

    private static ServiceProvider BuildKeylessProvider(
        SyntheticTokenCredential credential,
        CapturingLoggerProvider logs,
        out RecordingConfigurationSource reads,
        Action<IServiceCollection>? alsoRegister = null)
    {
        RecordingConfigurationSource? recorded = null;
        var provider = BuildProvider(
            WithFallbackConnection(new()
            {
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
                [TABLE_NAME_KEY] = SyntheticTableNames.Initial,
            }),
            configure: services =>
            {
                services.AddSingleton(new TableStorageCredential(() => credential));
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
                alsoRegister?.Invoke(services);
            },
            source: values => recorded = new RecordingConfigurationSource(values));
        GiveTheValidatedConfirmStoreAFallbackName(provider);
        reads = recorded!;
        return provider;
    }

    // Loopback-only legacy connections under a test-specific name, the deployed name and the rate-limit default.
    private static Dictionary<string, string?> WithFallbackConnection(Dictionary<string, string?> settings) =>
        SyntheticStorageConnection.WithLoopbackShadows(settings, FALLBACK_CONNECTION_NAME);

    private static void GiveTheValidatedConfirmStoreAFallbackName(ServiceProvider provider)
    {
        provider.GetRequiredService<IStartupValidator>().Validate();
        KeylessConfirmFallback.Name(provider, FALLBACK_CONNECTION_NAME);
    }

    private static void AssertNoConnectionStringLookups(RecordingConfigurationSource reads) =>
        reads.AssertNoConnectionStringLookups(TABLE_SERVICE_URI_KEY, SyntheticStorageConnection.ShadowedNames(FALLBACK_CONNECTION_NAME));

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
            [STORAGE_TYPE_KEY] = nameof(AiConfirmTokenStorageType.Azure),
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

    // The store only tags Activity.Current. A private Activity (created by no named ActivitySource) on
    // its own random trace carries those tags, and no other test's.
    private static async Task<(Exception? Thrown, Activity Activity)> CaptureAsync(Func<Task> action)
    {
        using var activity = new Activity("AB674.ConfirmTokenStoreAuthenticationTests");
        activity.SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        activity.Start();
        var thrown = await Record.ExceptionAsync(action);
        return (thrown, activity);
    }
}
