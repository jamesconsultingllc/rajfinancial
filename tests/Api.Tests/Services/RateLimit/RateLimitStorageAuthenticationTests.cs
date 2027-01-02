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
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Tests.Services.RateLimit;

/// <summary>
/// AB#674 S1: opt-in keyless (system-assigned managed identity) Table Storage path for the
/// rate-limit store, exercised through the real <c>AddRajFinancialRateLimit</c> registration.
/// All credentials are synthetic and fail before any request is sent, so no test acquires a
/// token or touches the network. Account names are fictitious.
/// </summary>
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class RateLimitStorageAuthenticationTests : IDisposable
{
    private const string KEYLESS_ACCOUNT = SyntheticTableEndpoints.RateLimitAccount;
    private const string USER_HASH = SyntheticStoreInputs.UserHash;
    private const string KEYLESS_ENDPOINT = SyntheticTableEndpoints.RateLimit;
    private const string SAS_MARKER_ENDPOINT = KEYLESS_ENDPOINT + SyntheticTableEndpoints.SasMarkerQuery;
    private const string DEVELOPMENT_STORAGE = SyntheticStorageConnection.DevelopmentStorage;
    private const string KEYLESS_MODE = StorageAuthenticationModes.SystemAssignedManagedIdentity;
    private const string CONNECTION_STRING_MODE = StorageAuthenticationModes.ConnectionString;
    private const string REQUEST_FAILED_REASON = TableStoreFailures.RequestFailedReason;
    private const string CLEANUP_TABLE_INIT_FAILED_REASON = TableStoreFailures.CleanupTableInitFailedReason;
    private const string STORAGE_SCOPE = TableStorageCredential.StorageScope;
    private const string AUTHENTICATION_KEY = StorageConfigurationKeys.RateLimitAuthentication;
    private const string TABLE_SERVICE_URI_KEY = StorageConfigurationKeys.RateLimitTableServiceUri;
    private const string CONNECTION_NAME_KEY = StorageConfigurationKeys.RateLimitConnectionName;

    private static readonly RateLimitPolicy FailClosedPolicy = SyntheticRateLimitPolicies.FailClosed;
    private static readonly RateLimitPolicy FailOpenPolicy = SyntheticRateLimitPolicies.FailOpen;

    // The keyless paths here need the workload-identity token-file variable unset, whatever the runner sets.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new() { [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.RateLimitDefaultConnectionName)] = DEVELOPMENT_STORAGE },
            StubHostEnvironment.Development,
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker());
            }));

        var client = provider.GetRequiredService<TableServiceClient>();
        var store = provider.GetRequiredService<IRateLimitStore>();

        client.AccountName.Should().Be(SyntheticStorageConnection.DevelopmentStorageAccount);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.CreateIfMissing,
            TableStoreProbe.LegacyCreatesMissingTable);
        TableStoreProbe.BoundTableNameOf(store).Should().BeNull(TableStoreProbe.LegacyReadsTableNameAtFirstUse);
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = SyntheticStorageConnection.UniqueName("AB674_RL_LOOKUP_");
        try
        {
            const string fromConnectionStrings = "examplerlcs01";
            const string fromTopLevel = "examplerltop01";
            const string fromEnvironment = "examplerlenv01";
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
            settings[CONNECTION_NAME_KEY] = name;
            using var provider = BuildProvider(settings);
            return provider.GetRequiredService<TableServiceClient>().AccountName;
        }
    }

    [Fact]
    public void Keyless_mode_targets_the_configured_endpoint_even_when_a_connection_string_exists_under_the_configured_name()
    {
        var credential = SyntheticTokenCredential.NeverCalled();
        using var provider = BuildProvider(
            new()
            {
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
                [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => credential)));

        var client = provider.GetRequiredService<TableServiceClient>();

        client.AccountName.Should().Be(KEYLESS_ACCOUNT);
        client.Uri.Should().Be(new Uri(KEYLESS_ENDPOINT));
        credential.Calls.Should().Be(0, "building the client performs no I/O");
    }

    [Fact]
    public async Task Keyless_mode_never_looks_up_the_configured_connection_string_even_after_a_failure()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? reads = null;
        using var provider = BuildProvider(
            SyntheticStorageConnection.WithLoopbackShadows(
                new()
                {
                    [AUTHENTICATION_KEY] = KEYLESS_MODE,
                    [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
                    // The configured name is test-specific, never a deployed one. It, the deployed name and the
                    // default are shadowed with a loopback-only connection, so a regression onto the legacy path
                    // under any of them stays local and is seen. The spy observes IConfiguration lookups only,
                    // not direct environment-variable reads.
                    [CONNECTION_NAME_KEY] = LEGACY_CONNECTION_NAME,
                },
                LEGACY_CONNECTION_NAME),
            configure: services => services.AddSingleton(new TableStorageCredential(() => credential)),
            source: values => reads = new RecordingConfigurationSource(values));

        provider.GetRequiredService<IStartupValidator>().Validate();
        var store = provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync(USER_HASH, FailClosedPolicy, CancellationToken.None);
        var deleted = await store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        deleted.Should().Be(0);
        credential.Calls.Should().BeGreaterThan(0, "the failures must come from the identity path");
        reads!.AssertNoConnectionStringLookups(TABLE_SERVICE_URI_KEY, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    // An SDK operation started inline while the store is validated, resolved or constructed would request
    // a token without any GetToken reference in the registration code, which the architecture rule scans.
    [Fact]
    public void Keyless_store_validation_and_resolution_request_no_token()
    {
        var credential = SyntheticTokenCredential.NeverCalled();
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider());

        provider.GetRequiredService<IStartupValidator>().Validate();
        provider.GetRequiredService<IRateLimitStore>();

        credential.Calls.Should().Be(0, "validating, resolving or constructing the keyless store does no identity work");
    }

    [Fact]
    public void Keyless_mode_needs_no_connection_string_setting_and_ignores_the_connection_name()
    {
        using var provider = BuildProvider(
            new()
            {
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
                [CONNECTION_NAME_KEY] = "",
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var client = provider.GetRequiredService<TableServiceClient>();

        client.AccountName.Should().Be(KEYLESS_ACCOUNT);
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

        provider.GetRequiredService<TableServiceClient>();
        provider.GetRequiredService<IRateLimitStore>();

        identityClientsCreated.Should().Be(0, "resolving the keyless client and store must not create the identity client");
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
    [InlineData(RateLimitFailureMode.FailClosed, false)]
    [InlineData(RateLimitFailureMode.FailOpen, false)]
    [InlineData(RateLimitFailureMode.FailClosed, true)]
    [InlineData(RateLimitFailureMode.FailOpen, true)]
    public async Task Keyless_identity_failure_applies_the_policy_failure_mode_without_creating_the_table_or_leaking_identity_text(
        RateLimitFailureMode failureMode,
        bool identityEndpointTimesOut)
    {
        var credential = identityEndpointTimesOut
            ? SyntheticTokenCredential.TimingOutWithMarker()
            : SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs);
        var store = provider.GetRequiredService<IRateLimitStore>();
        var policy = failureMode == RateLimitFailureMode.FailClosed ? FailClosedPolicy : FailOpenPolicy;

        var (decision, activity) = await CaptureStoreActivityAsync(
            () => store.TryConsumeAsync(USER_HASH, policy, CancellationToken.None));

        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        credential.Calls.Should().BeInRange(1, 2,
            "at most one token request per parallel counter read (minute and hour); the sanitized failure is not retried");
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == STORAGE_SCOPE);
        activity.Should().NotBeNull();
        activity.StatusDescription.Should().Be(REQUEST_FAILED_REASON,
            "identity mode must skip CreateIfNotExists, so the first failure is a data request, not table init");
        activity.GetTagItem(RateLimitTelemetry.ErrorTypeTag).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KEYLESS_ACCOUNT);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_cancellation_during_token_acquisition_propagates_instead_of_applying_the_failure_mode()
    {
        using var cts = new CancellationTokenSource();
        var cancellation = cts.Token;
        var credential = new SyntheticTokenCredential(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cancellation);
        });
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider());
        var store = provider.GetRequiredService<IRateLimitStore>();

        var act = () => store.TryConsumeAsync(USER_HASH, FailOpenPolicy, cancellation);

        var thrown = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        // Azure.Core's shared token cache hands every waiter its own TaskCanceledException, which
        // carries no cancellation token; callers (RateLimitMiddleware, ExceptionMiddleware) catch any
        // OperationCanceledException. What matters here: cancellation, with nothing attached.
        thrown.InnerException.Should().BeNull("no identity-side exception travels with the cancellation");
    }

    [Fact]
    public async Task Keyless_client_keeps_its_no_create_policy_even_when_resolved_before_the_store()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider());

        // Resolve the client first, then change the options the store factory reads before the store is built.
        _ = provider.GetRequiredService<TableServiceClient>();
        provider.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue.StorageAuthentication =
            TableStorageAuthentication.ConnectionString;
        var store = provider.GetRequiredService<IRateLimitStore>();

        var (_, activity) = await CaptureStoreActivityAsync(
            () => store.TryConsumeAsync(USER_HASH, FailClosedPolicy, CancellationToken.None));

        activity.Should().NotBeNull();
        activity.StatusDescription.Should().Be(REQUEST_FAILED_REASON,
            "the store must keep the no-create policy chosen with the keyless client it uses");
    }

    [Fact]
    public async Task Keyless_cleanup_identity_failure_returns_zero_like_a_failed_legacy_table_init()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        var logs = new CapturingLoggerProvider();
        using var provider = BuildKeylessProvider(credential, logs);
        var store = provider.GetRequiredService<IRateLimitStore>();
        using var errors = new RateLimitStoreErrorRecorder();

        var deleted = await store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        deleted.Should().Be(0);
        IEnumerable<(long Value, string? Reason)> expected = [(1, CLEANUP_TABLE_INIT_FAILED_REASON)];
        errors.Measurements.Should().Equal(expected, "exactly one store error, tagged as a failed table init");
        credential.Calls.Should().BeGreaterThan(0);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public void Keyless_mode_without_an_endpoint_fails_validation()
    {
        var failures = ValidationFailures(new() { [AUTHENTICATION_KEY] = KEYLESS_MODE });

        failures.Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
    }

    [Fact]
    public void Keyless_mode_is_rejected_in_Development()
    {
        var failures = ValidationFailures(
            new()
            {
                [AUTHENTICATION_KEY] = KEYLESS_MODE,
                [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
            },
            StubHostEnvironment.Development);

        failures.Should().Contain(f =>
            f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal) && f.Contains(StubHostEnvironment.Development));
    }

    [Fact]
    public void Connection_string_mode_with_an_endpoint_is_rejected_as_a_half_switch()
    {
        var failures = ValidationFailures(new()
        {
            [AUTHENTICATION_KEY] = CONNECTION_STRING_MODE,
            [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
        });

        failures.Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
    }

    // Only null or empty is unset; a white-space-only endpoint is an incomplete setting, not a default.
    [Theory]
    [InlineData(null, WhiteSpaceValues.Space)]
    [InlineData(null, WhiteSpaceValues.TabAndLineBreaks)]
    [InlineData(CONNECTION_STRING_MODE, WhiteSpaceValues.Spaces)]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            [TABLE_SERVICE_URI_KEY] = endpoint,
        };
        if (mode is not null)
            settings[AUTHENTICATION_KEY] = mode;
        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle().Which.Should().StartWith(TABLE_SERVICE_URI_KEY).And.Contain(StorageValidationMessages.HalfAppliedSwitch);
    }

    [Theory]
    [InlineData(KEYLESS_MODE, StubHostEnvironment.Production)]
    [InlineData(KEYLESS_MODE, StubHostEnvironment.Development)]
    [InlineData(CONNECTION_STRING_MODE, StubHostEnvironment.Production)]
    public void Endpoint_failures_never_echo_the_configured_value(string mode, string environment)
    {
        var failures = ValidationFailures(
            new()
            {
                [AUTHENTICATION_KEY] = mode,
                [TABLE_SERVICE_URI_KEY] = SAS_MARKER_ENDPOINT,
            },
            environment);

        failures.Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
        failures.Should().NotContain(f =>
            f.Contains(SyntheticTokenCredential.InertMarker) || f.Contains(SyntheticTableEndpoints.SasSignatureParameter) || f.Contains(KEYLESS_ACCOUNT));
    }

    [Theory]
    [InlineData(StorageAuthenticationModes.UndefinedNumberText)]
    [InlineData("-1")]
    [InlineData("-01")]
    public void Undefined_authentication_value_is_rejected_without_echoing_it(string value)
    {
        var failures = ValidationFailures(new() { [AUTHENTICATION_KEY] = value });

        var failure = failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal)).Which;
        failure.Should().Contain(StorageValidationMessages.NotADefinedValue).And.NotContain(value);
    }

    // Surrounding white space is trimmed as string.Trim does (spaces, tabs, line breaks); an ASCII
    // integer binds by its value, so leading zeros and "-0" are accepted.
    [Theory]
    [InlineData("1", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData(" 1 ", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("\t1\r\n", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("01", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("systemassignedmanagedidentity", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("SYSTEMASSIGNEDMANAGEDIDENTITY", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("\tSystemAssignedManagedIdentity\n", TableStorageAuthentication.SystemAssignedManagedIdentity)]
    [InlineData("0", TableStorageAuthentication.ConnectionString)]
    [InlineData("-0", TableStorageAuthentication.ConnectionString)]
    [InlineData("\r\nconnectionstring\t", TableStorageAuthentication.ConnectionString)]
    public void Authentication_binding_trims_surrounding_white_space_and_accepts_any_casing_or_the_integer_value(
        string value, TableStorageAuthentication expected)
    {
        var settings = new Dictionary<string, string?> { [AUTHENTICATION_KEY] = value };
        if (expected == TableStorageAuthentication.SystemAssignedManagedIdentity)
            settings[TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT;
        using var provider = BuildProvider(settings);

        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication.Should().Be(expected);
    }

    [Theory]
    [InlineData(SyntheticTokenCredential.InertMarker)]
    [InlineData(SAS_MARKER_ENDPOINT)]
    [InlineData("1," + SyntheticTokenCredential.InertMarker)]
    [InlineData(StorageAuthenticationModes.NumberWithTrailingNul + SyntheticTokenCredential.InertMarker)]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it(string value)
    {
        using var provider = BuildProvider(new() { [AUTHENTICATION_KEY] = value });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(SyntheticTableEndpoints.SasSignatureParameter);
    }

    [Fact]
    public void Comma_combined_authentication_names_are_not_treated_as_identity_mode()
    {
        var failures = ValidationFailures(new()
        {
            [AUTHENTICATION_KEY] = CONNECTION_STRING_MODE + "," + KEYLESS_MODE,
            [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
        });

        failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
    }

    // Only an absent setting means ConnectionString; an explicit blank or malformed selector is an
    // incomplete setting and must fail startup instead of silently selecting the connection string.
    [Theory]
    [InlineData("")]
    [InlineData(WhiteSpaceValues.Spaces)]
    [InlineData(StorageAuthenticationModes.NumberWithTrailingNul)]
    [InlineData("\u0000")]
    [InlineData("\u00071")]
    [InlineData("SystemAssignedManagedIdentity\u0000")]
    [InlineData("Connection\tString")]
    [InlineData("1 1")]
    [InlineData("+1")]
    [InlineData("0x1")]
    [InlineData("\uFF11")]
    [InlineData("2147483648")]
    public void Explicit_blank_or_malformed_authentication_fails_startup_validation(string value)
    {
        using var provider = BuildProvider(new()
        {
            [AUTHENTICATION_KEY] = value,
            [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
    }

    // The binder does not call the converter for an explicit null or a section with child keys,
    // so these shapes are detected separately and rejected like any other malformed selector.
    [Theory]
    [InlineData(SelectorShape.ExplicitNull)]
    [InlineData(SelectorShape.ChildKeysOnly)]
    [InlineData(SelectorShape.ValueWithChildKeys)]
    public void Explicit_null_or_object_shaped_authentication_fails_startup_validation(SelectorShape shape)
    {
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
        };
        SelectorShapeSettings.Apply(settings, AUTHENTICATION_KEY, shape);

        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AUTHENTICATION_KEY, StringComparison.Ordinal))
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
        var settings = new Dictionary<string, string?>
        {
            [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            [TABLE_SERVICE_URI_KEY + StorageConfigurationKeys.ValueChildSuffix] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AUTHENTICATION_KEY] = KEYLESS_MODE;
        if (withValue)
            settings[TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT;

        using var provider = BuildProvider(settings);

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            TABLE_SERVICE_URI_KEY + StorageValidationMessages.SectionShapedSuffix);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(KEYLESS_ACCOUNT);
    }

    // An explicit null or empty endpoint is an unset endpoint, as before: valid on the connection-string path.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Explicit_null_or_empty_endpoint_on_the_connection_string_path_is_unset(string? endpoint)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [CONNECTION_NAME_KEY] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DEVELOPMENT_STORAGE,
            [TABLE_SERVICE_URI_KEY] = endpoint,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().NotThrow();
    }

    [Fact]
    public void Absent_authentication_keeps_the_connection_string_default()
    {
        using var provider = BuildProvider([]);

        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication
            .Should().Be(TableStorageAuthentication.ConnectionString);
    }

    [Fact]
    public void Authentication_rules_still_apply_when_rate_limiting_is_disabled()
    {
        var failures = ValidationFailures(new()
        {
            [StorageConfigurationKeys.RateLimitEnabled] = "false",
            [AUTHENTICATION_KEY] = KEYLESS_MODE,
        });

        failures.Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
    }

    [Fact]
    public void Authentication_rules_run_at_host_startup()
    {
        using var provider = BuildProvider(new() { [AUTHENTICATION_KEY] = KEYLESS_MODE });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().Contain(f => f.StartsWith(TABLE_SERVICE_URI_KEY, StringComparison.Ordinal));
    }

    // AB#674 D2 B: the storage validator reads the token-file variable once, when the options system creates it, and
    // IOptions<T> validates with that same singleton, so its separate first validation after the variable appears
    // still passes. A validator created again for IOptions<T> would read the variable then and reject.
    [Fact]
    public void A_first_IOptions_read_after_the_variable_appears_reuses_the_startup_check()
    {
        using var provider = BuildKeylessProvider(SyntheticTokenCredential.NeverCalled(), new CapturingLoggerProvider());
        provider.GetRequiredService<IStartupValidator>().Validate();
        tokenFile.Set(KeylessCredentialInputs.TokenFilePath);

        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication
            .Should().Be(TableStorageAuthentication.SystemAssignedManagedIdentity);
    }

    // AB#674 B1: the keyless client and its table name come from one validated read, made when the client or the store
    // is first resolved. A reload before first use, to another endpoint and table or to the connection-string path,
    // changes neither, and the store still never looks up a connection string.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_keyless_store_keeps_the_endpoint_and_table_it_was_built_with_across_a_reload_before_first_use(
        bool storeResolvedFirst, bool switchToConnectionString)
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? reads = null;
        using var provider = BuildKeylessProvider(
            credential, new CapturingLoggerProvider(), values => reads = new RecordingConfigurationSource(values));
        provider.GetRequiredService<IStartupValidator>().Validate();
        if (storeResolvedFirst)
            provider.GetRequiredService<IRateLimitStore>();
        else
            provider.GetRequiredService<TableServiceClient>();

        ReloadTarget(provider, switchToConnectionString);
        var store = provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync(USER_HASH, FailClosedPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        AssertFirstUseTable(store, KEYLESS_ACCOUNT, SyntheticTableNames.Initial);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.RequireExisting);
        credential.Calls.Should().BeGreaterThan(0, "the failure must come from the identity path");
        reads!.AssertNoConnectionStringLookups(TABLE_SERVICE_URI_KEY, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    [Fact]
    public async Task A_keyless_store_first_resolved_after_a_reload_uses_the_reloaded_endpoint_and_table()
    {
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? reads = null;
        using var provider = BuildKeylessProvider(
            credential, new CapturingLoggerProvider(), values => reads = new RecordingConfigurationSource(values));
        provider.GetRequiredService<IStartupValidator>().Validate();

        ReloadTarget(provider, switchToConnectionString: false);
        var store = provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync(USER_HASH, FailClosedPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        AssertFirstUseTable(store, SyntheticTableEndpoints.ExampleAccount, SyntheticTableNames.Reloaded);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.RequireExisting);
        credential.Calls.Should().BeGreaterThan(0, "the failure must come from the identity path");
        reads!.AssertNoConnectionStringLookups(TABLE_SERVICE_URI_KEY, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    // AC1: as before AB#674, the connection-string client reads its connection name from IOptions<RateLimitOptions>,
    // whose first read the host keeps. A later reload that only the options monitor sees does not move it.
    [Fact]
    public void The_connection_string_client_reads_its_connection_name_from_the_first_IOptions_read_as_before()
    {
        var first = SyntheticStorageConnection.UniqueName("AB674_RL_FIRST_");
        var reloaded = SyntheticStorageConnection.UniqueName("AB674_RL_RELOADED_");
        using var provider = BuildProvider(new()
        {
            [CONNECTION_NAME_KEY] = first,
            [StorageConfigurationKeys.ConnectionString(first)] = DEVELOPMENT_STORAGE,
            [StorageConfigurationKeys.ConnectionString(reloaded)] = SyntheticStorageConnection.LoopbackOnly,
        });
        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageConnectionName.Should().Be(first);

        ConfigurationReload.Apply(provider.GetRequiredService<IConfiguration>(), (CONNECTION_NAME_KEY, reloaded));
        provider.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue.StorageConnectionName
            .Should().Be(reloaded, "the reload must have been validated and applied");

        provider.GetRequiredService<TableServiceClient>().AccountName
            .Should().Be(SyntheticStorageConnection.DevelopmentStorageAccount);
    }

    // AB#674 B1: with rate limiting disabled the store is still built for its cleanup timer, and a keyless store keeps
    // the table name it read with its client, so that name is validated even then. The connection-string path keeps
    // develop's disabled behaviour and validates nothing. RetryAttempts=0 fails only the enabled checks, so a keyless
    // host given the full enabled validation while disabled fails too.
    [Theory]
    [InlineData(KEYLESS_MODE, "", true)]
    [InlineData(KEYLESS_MODE, SyntheticTableNames.Malformed, true)]
    [InlineData(KEYLESS_MODE, SyntheticTableNames.Initial, false)]
    [InlineData(CONNECTION_STRING_MODE, "", false)]
    [InlineData(CONNECTION_STRING_MODE, SyntheticTableNames.Malformed, false)]
    public void While_rate_limiting_is_disabled_only_a_keyless_table_name_is_validated(
        string authentication, string tableName, bool rejected)
    {
        using var provider = BuildProvider(new()
        {
            [StorageConfigurationKeys.RateLimitEnabled] = "false",
            [AUTHENTICATION_KEY] = authentication,
            [TABLE_SERVICE_URI_KEY] = authentication == KEYLESS_MODE ? KEYLESS_ENDPOINT : null,
            [TABLE_NAME_KEY] = tableName,
            [StorageConfigurationKeys.RateLimitRetryAttempts] = "0",
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        if (rejected)
            act.Should().Throw<OptionsValidationException>().Which.Failures.Should().NotBeEmpty()
                .And.OnlyContain(f => f.StartsWith(TABLE_NAME_KEY, StringComparison.Ordinal));
        else
            act.Should().NotThrow();
    }

    // The Azure table-name check's $ also matches before a final line feed, and Azure reserves the name "tables" in any
    // letter case. A keyless store keeps the name it was given, so its name must follow every rule through its last
    // character, with rate limiting enabled or not, and the rejection is one fixed text; the connection-string check is
    // unchanged from develop.
    [Theory]
    [InlineData(KEYLESS_MODE, true, SyntheticTableNames.EndingInLineFeed, true)]
    [InlineData(KEYLESS_MODE, false, SyntheticTableNames.EndingInLineFeed, true)]
    [InlineData(CONNECTION_STRING_MODE, true, SyntheticTableNames.EndingInLineFeed, false)]
    [InlineData(KEYLESS_MODE, true, SyntheticTableNames.Reserved, true)]
    [InlineData(KEYLESS_MODE, false, SyntheticTableNames.ReservedOtherCase, true)]
    [InlineData(CONNECTION_STRING_MODE, true, SyntheticTableNames.Reserved, false)]
    public void A_table_name_the_legacy_check_accepts_but_Azure_rejects_fails_only_in_keyless_mode(
        string authentication, bool enabled, string tableName, bool rejected)
    {
        using var provider = BuildProvider(new()
        {
            [StorageConfigurationKeys.RateLimitEnabled] = enabled ? "true" : "false",
            [AUTHENTICATION_KEY] = authentication,
            [TABLE_SERVICE_URI_KEY] = authentication == KEYLESS_MODE ? KEYLESS_ENDPOINT : null,
            [TABLE_NAME_KEY] = tableName,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        if (rejected)
            act.Should().Throw<OptionsValidationException>().Which.Failures.Should().Equal(KEYLESS_TABLE_NAME_FAILURE);
        else
            act.Should().NotThrow();
    }

    // The keyless check's own length and character bounds (the connection-string bounds are develop's tests).
    [Theory]
    [MemberData(nameof(KeylessTableNameBounds))]
    public void Keyless_table_names_follow_the_Azure_length_and_character_rules(string tableName, bool rejected)
    {
        using var provider = BuildProvider(new()
        {
            [StorageConfigurationKeys.RateLimitEnabled] = "true",
            [AUTHENTICATION_KEY] = KEYLESS_MODE,
            [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
            [TABLE_NAME_KEY] = tableName,
        });

        var act = provider.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        if (rejected)
            act.Should().Throw<OptionsValidationException>().Which.Failures.Should().Equal(KEYLESS_TABLE_NAME_FAILURE);
        else
            act.Should().NotThrow();
    }

    public static TheoryData<string, bool> KeylessTableNameBounds => new()
    {
        { "abc", false },
        { "a" + new string('b', 62), false },
        { "ab", true },
        { "a" + new string('b', 63), true },
        { "table-name", true },
        { "table_name", true },
    };

    private const string KEYLESS_TABLE_NAME_FAILURE =
        TABLE_NAME_KEY + " " + StorageValidationMessages.KeylessTableNameRule;

    // An authentication value that matches no mode after validation (a later change to the validated value) fails
    // closed whichever of the store or the client resolves first: no client, no connection-string lookup and no token
    // request, and the message names the setting but not the value.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_unrecognized_authentication_value_after_validation_fails_closed(bool storeResolvedFirst)
    {
        var credential = SyntheticTokenCredential.NeverCalled();
        RecordingConfigurationSource? reads = null;
        using var provider = BuildKeylessProvider(
            credential, new CapturingLoggerProvider(), values => reads = new RecordingConfigurationSource(values));
        provider.GetRequiredService<IStartupValidator>().Validate();
        provider.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue.StorageAuthentication =
            TableStorageAuthenticationConverter.Unrecognized;

        Action act = storeResolvedFirst
            ? provider.Invoking(p => { _ = p.GetRequiredService<IRateLimitStore>(); })
            : provider.Invoking(p => { _ = p.GetRequiredService<TableServiceClient>(); });

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(AUTHENTICATION_KEY)
            .And.NotContain(((int)TableStorageAuthenticationConverter.Unrecognized).ToString(CultureInfo.InvariantCulture));
        credential.Calls.Should().Be(0);
        reads!.AssertNoConnectionStringLookups(TABLE_SERVICE_URI_KEY, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    // As before AB#674, the connection-string store uses whichever TableServiceClient DI resolves. The configured
    // connection name is unique and unset, so building the configured client instead would throw.
    [Fact]
    public void The_connection_string_store_uses_a_TableServiceClient_registered_after_AddRajFinancialRateLimit()
    {
        var replacement = new TableServiceClient(DEVELOPMENT_STORAGE);
        var services = BuildServices(new() { [CONNECTION_NAME_KEY] = SyntheticStorageConnection.UniqueName(UNSET_CONNECTION_NAME_PREFIX) });
        services.AddSingleton(replacement);
        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IRateLimitStore>();

        TableStoreProbe.ClientOf(store).Should().BeSameAs(replacement);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.CreateIfMissing, TableStoreProbe.LegacyCreatesMissingTable);
        TableStoreProbe.BoundTableNameOf(store).Should().BeNull(TableStoreProbe.LegacyReadsTableNameAtFirstUse);
    }

    // The keyless store's client, no-create policy and table name come from one read; a replaced registration
    // never pairs another client with them.
    [Fact]
    public void The_keyless_store_ignores_a_TableServiceClient_registered_after_AddRajFinancialRateLimit()
    {
        var services = BuildKeylessServices(SyntheticTokenCredential.NeverCalled(), new CapturingLoggerProvider());
        services.AddSingleton(new TableServiceClient(SyntheticStorageConnection.LoopbackOnly));
        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IRateLimitStore>();

        TableStoreProbe.ClientOf(store).AccountName.Should().Be(KEYLESS_ACCOUNT);
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.RequireExisting);
        TableStoreProbe.BoundTableNameOf(store).Should().Be(SyntheticTableNames.Initial);
    }

    // ActivatorUtilities.CreateInstance resolves an omitted optional constructor parameter from DI before using its
    // default, so the composition passes the table name explicitly on both paths: a string registered in DI never
    // becomes it (the connection-string store would refuse to construct with one).
    [Fact]
    public void A_string_registered_in_DI_never_becomes_the_store_table_name()
    {
        var legacyServices = BuildServices(new() { [CONNECTION_NAME_KEY] = SyntheticStorageConnection.UniqueName(UNSET_CONNECTION_NAME_PREFIX) });
        legacyServices.AddSingleton(new TableServiceClient(DEVELOPMENT_STORAGE));
        legacyServices.AddSingleton(SyntheticTableNames.RegisteredStringService);
        using var legacyProvider = legacyServices.BuildServiceProvider();

        var legacy = legacyProvider.GetRequiredService<IRateLimitStore>();

        TableStoreProbe.ProvisioningOf(legacy).Should().Be(TableProvisioning.CreateIfMissing, TableStoreProbe.LegacyCreatesMissingTable);
        TableStoreProbe.BoundTableNameOf(legacy).Should().BeNull(TableStoreProbe.LegacyReadsTableNameAtFirstUse);

        var keylessServices = BuildKeylessServices(SyntheticTokenCredential.NeverCalled(), new CapturingLoggerProvider());
        keylessServices.AddSingleton(SyntheticTableNames.RegisteredStringService);
        using var keylessProvider = keylessServices.BuildServiceProvider();

        TableStoreProbe.BoundTableNameOf(keylessProvider.GetRequiredService<IRateLimitStore>())
            .Should().Be(SyntheticTableNames.Initial);
    }

    private const string LEGACY_CONNECTION_NAME = SyntheticStorageConnection.ExampleLegacyName;
    private const string TABLE_NAME_KEY = StorageConfigurationKeys.RateLimitTableName;

    // Prefix of a connection name that each test makes unique and leaves unset, so building the configured
    // connection-string client from it would throw.
    private const string UNSET_CONNECTION_NAME_PREFIX = "AB674_RL_UNSET_";

    // Reloads another keyless endpoint and table, or a switch to the connection-string path with another table, and
    // checks that the options monitor validated and applied it.
    private static void ReloadTarget(IServiceProvider provider, bool switchToConnectionString)
    {
        var configuration = provider.GetRequiredService<IConfiguration>();
        if (switchToConnectionString)
            ConfigurationReload.Apply(
                configuration,
                (AUTHENTICATION_KEY, CONNECTION_STRING_MODE),
                (TABLE_SERVICE_URI_KEY, null),
                (TABLE_NAME_KEY, SyntheticTableNames.Reloaded));
        else
            ConfigurationReload.Apply(
                configuration,
                (TABLE_SERVICE_URI_KEY, SyntheticTableEndpoints.Example),
                (TABLE_NAME_KEY, SyntheticTableNames.Reloaded));

        var reloaded = provider.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue;
        reloaded.TableName.Should().Be(SyntheticTableNames.Reloaded, "the reload must have been validated and applied");
        reloaded.StorageAuthentication.Should().Be(switchToConnectionString
            ? TableStorageAuthentication.ConnectionString
            : TableStorageAuthentication.SystemAssignedManagedIdentity);
    }

    private static void AssertFirstUseTable(IRateLimitStore store, string account, string table)
    {
        var tableClient = TableStoreProbe.TableOf(store);
        tableClient.Should().NotBeNull("first use caches the table client before its first request");
        tableClient.AccountName.Should().Be(account);
        tableClient.Name.Should().Be(table);
    }

    private static ServiceProvider BuildKeylessProvider(
        SyntheticTokenCredential credential,
        CapturingLoggerProvider logs,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null) =>
        BuildKeylessServices(credential, logs, source).BuildServiceProvider();

    private static ServiceCollection BuildKeylessServices(
        SyntheticTokenCredential credential,
        CapturingLoggerProvider logs,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null) =>
        BuildServices(
            SyntheticStorageConnection.WithLoopbackShadows(
                new()
                {
                    [AUTHENTICATION_KEY] = KEYLESS_MODE,
                    [TABLE_SERVICE_URI_KEY] = KEYLESS_ENDPOINT,
                    [TABLE_NAME_KEY] = SyntheticTableNames.Initial,
                    [StorageConfigurationKeys.RateLimitRetryAttempts] = SyntheticRateLimitPolicies.SingleAttempt.ToString(CultureInfo.InvariantCulture),
                    [StorageConfigurationKeys.RateLimitJitterMaxMs] = SyntheticRateLimitPolicies.NoJitterMs.ToString(CultureInfo.InvariantCulture),
                    // A test-specific name, shadowed with the deployed name and the default: a regression onto
                    // the legacy path stays on loopback instead of finding a real connection.
                    [CONNECTION_NAME_KEY] = LEGACY_CONNECTION_NAME,
                },
                LEGACY_CONNECTION_NAME),
            configure: services =>
            {
                services.AddSingleton(new TableStorageCredential(() => credential));
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            },
            source: source);

    private static IReadOnlyList<string> ValidationFailures(
        Dictionary<string, string?> settings,
        string environment = StubHostEnvironment.Production)
    {
        using var provider = BuildProvider(settings, environment);

        var act = provider.Invoking(p => p.GetRequiredService<IOptions<RateLimitOptions>>().Value);

        return act.Should().Throw<OptionsValidationException>().Which.Failures.ToList();
    }

    private static ServiceProvider BuildProvider(
        Dictionary<string, string?> settings,
        string environment = StubHostEnvironment.Production,
        Action<IServiceCollection>? configure = null,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null) =>
        BuildServices(settings, environment, configure, source).BuildServiceProvider();

    private static ServiceCollection BuildServices(
        Dictionary<string, string?> settings,
        string environment = StubHostEnvironment.Production,
        Action<IServiceCollection>? configure = null,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null)
    {
        var values = new Dictionary<string, string?>(RequiredRateLimitSettings.PremiumAiTierPolicy);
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
        services.AddRajFinancialRateLimit(configuration);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        return services;
    }

    // Other tests emit spans with the same name concurrently, so only this call's own trace counts.
    private static async Task<(RateLimitDecision Decision, Activity? StoreActivity)> CaptureStoreActivityAsync(
        Func<Task<RateLimitDecision>> action)
    {
        using var parent = new Activity("AB674.RateLimitStorageAuthenticationTests")
            .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            .Start();
        var traceId = parent.TraceId;
        Activity? captured = null;
        using var listener = new ActivityListener();
        listener.ShouldListenTo = source => source.Name == RateLimitTelemetry.SourceName;
        listener.Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.TraceId == traceId
            ? ActivitySamplingResult.AllDataAndRecorded
            : ActivitySamplingResult.None;
        listener.ActivityStopped = activity =>
        {
            if (activity.OperationName == RateLimitTelemetry.ActivityStoreTryConsume && activity.TraceId == traceId)
                captured = activity;
        };
        ActivitySource.AddActivityListener(listener);

        var decision = await action();
        return (decision, captured);
    }
}
