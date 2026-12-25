using System.Diagnostics;
using System.Globalization;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using FluentAssertions;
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
public sealed class RateLimitStorageAuthenticationTests
{
    private const string KeylessAccount = SyntheticTableEndpoints.RateLimitAccount;
    private const string UserHash = SyntheticStoreInputs.UserHash;
    private const string KeylessEndpoint = SyntheticTableEndpoints.RateLimit;
    private const string SasMarkerEndpoint = KeylessEndpoint + SyntheticTableEndpoints.SasMarkerQuery;
    private const string DevelopmentStorage = SyntheticStorageConnection.DevelopmentStorage;
    private const string KeylessMode = StorageAuthenticationModes.SystemAssignedManagedIdentity;
    private const string ConnectionStringMode = StorageAuthenticationModes.ConnectionString;
    private const string RequestFailedReason = TableStoreFailures.RequestFailedReason;
    private const string CleanupTableInitFailedReason = TableStoreFailures.CleanupTableInitFailedReason;
    private const string StorageScope = TableStorageCredential.StorageScope;
    private const string AuthenticationKey = StorageConfigurationKeys.RateLimitAuthentication;
    private const string TableServiceUriKey = StorageConfigurationKeys.RateLimitTableServiceUri;
    private const string ConnectionNameKey = StorageConfigurationKeys.RateLimitConnectionName;

    private static readonly RateLimitPolicy FailClosedPolicy = SyntheticRateLimitPolicies.FailClosed;
    private static readonly RateLimitPolicy FailOpenPolicy = SyntheticRateLimitPolicies.FailOpen;

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new() { [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.RateLimitDefaultConnectionName)] = DevelopmentStorage },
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
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = SyntheticStorageConnection.UniqueName("AB674_RL_LOOKUP_");
        try
        {
            const string FromConnectionStrings = "examplerlcs01";
            const string FromTopLevel = "examplerltop01";
            const string FromEnvironment = "examplerlenv01";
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
            settings[ConnectionNameKey] = name;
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
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
                [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = SyntheticStorageConnection.LoopbackOnly,
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => credential)));

        var client = provider.GetRequiredService<TableServiceClient>();

        client.AccountName.Should().Be(KeylessAccount);
        client.Uri.Should().Be(new Uri(KeylessEndpoint));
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
                    [AuthenticationKey] = KeylessMode,
                    [TableServiceUriKey] = KeylessEndpoint,
                    // The configured name is test-specific, never a deployed one. It, the deployed name and the
                    // default are shadowed with a loopback-only connection, so a regression onto the legacy path
                    // under any of them stays local and is seen. The spy observes IConfiguration lookups only,
                    // not direct environment-variable reads.
                    [ConnectionNameKey] = LegacyConnectionName,
                },
                LegacyConnectionName),
            configure: services => services.AddSingleton(new TableStorageCredential(() => credential)),
            source: values => reads = new RecordingConfigurationSource(values));

        provider.GetRequiredService<IStartupValidator>().Validate();
        var store = provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync(UserHash, FailClosedPolicy, CancellationToken.None);
        var deleted = await store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        deleted.Should().Be(0);
        credential.Calls.Should().BeGreaterThan(0, "the failures must come from the identity path");
        reads!.AssertNoConnectionStringLookups(TableServiceUriKey, SyntheticStorageConnection.ShadowedNames(LegacyConnectionName));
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
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
                [ConnectionNameKey] = "",
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var client = provider.GetRequiredService<TableServiceClient>();

        client.AccountName.Should().Be(KeylessAccount);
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
            [AuthenticationKey] = KeylessMode,
            [TableServiceUriKey] = KeylessEndpoint,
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
            () => store.TryConsumeAsync(UserHash, policy, CancellationToken.None));

        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        credential.Calls.Should().BeInRange(1, 2,
            "at most one token request per parallel counter read (minute and hour); the sanitized failure is not retried");
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == StorageScope);
        activity.Should().NotBeNull();
        activity!.StatusDescription.Should().Be(RequestFailedReason,
            "identity mode must skip CreateIfNotExists, so the first failure is a data request, not table init");
        activity.GetTagItem(RateLimitTelemetry.ErrorTypeTag).Should().Be(nameof(RequestFailedException));
        SanitizedActivity.AssertCarriesNoIdentityText(activity, credential, KeylessAccount);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public async Task Keyless_cancellation_during_token_acquisition_propagates_instead_of_applying_the_failure_mode()
    {
        using var cts = new CancellationTokenSource();
        var credential = new SyntheticTokenCredential(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        using var provider = BuildKeylessProvider(credential, new CapturingLoggerProvider());
        var store = provider.GetRequiredService<IRateLimitStore>();

        var act = () => store.TryConsumeAsync(UserHash, FailOpenPolicy, cts.Token);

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

        // Resolve the client first, then change the cached options before the store is built.
        _ = provider.GetRequiredService<TableServiceClient>();
        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication =
            TableStorageAuthentication.ConnectionString;
        var store = provider.GetRequiredService<IRateLimitStore>();

        var (_, activity) = await CaptureStoreActivityAsync(
            () => store.TryConsumeAsync(UserHash, FailClosedPolicy, CancellationToken.None));

        activity.Should().NotBeNull();
        activity!.StatusDescription.Should().Be(RequestFailedReason,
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
        IEnumerable<(long Value, string? Reason)> expected = [(1, CleanupTableInitFailedReason)];
        errors.Measurements.Should().Equal(expected, "exactly one store error, tagged as a failed table init");
        credential.Calls.Should().BeGreaterThan(0);
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(logs);
    }

    [Fact]
    public void Keyless_mode_without_an_endpoint_fails_validation()
    {
        var failures = ValidationFailures(new() { [AuthenticationKey] = KeylessMode });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    [Fact]
    public void Keyless_mode_is_rejected_in_Development()
    {
        var failures = ValidationFailures(
            new()
            {
                [AuthenticationKey] = KeylessMode,
                [TableServiceUriKey] = KeylessEndpoint,
            },
            StubHostEnvironment.Development);

        failures.Should().Contain(f =>
            f.StartsWith(AuthenticationKey, StringComparison.Ordinal) && f.Contains(StubHostEnvironment.Development));
    }

    [Fact]
    public void Connection_string_mode_with_an_endpoint_is_rejected_as_a_half_switch()
    {
        var failures = ValidationFailures(new()
        {
            [AuthenticationKey] = ConnectionStringMode,
            [TableServiceUriKey] = KeylessEndpoint,
        });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    // Only null or empty is unset; a white-space-only endpoint is an incomplete setting, not a default.
    [Theory]
    [InlineData(null, WhiteSpaceValues.Space)]
    [InlineData(null, WhiteSpaceValues.TabAndLineBreaks)]
    [InlineData(ConnectionStringMode, WhiteSpaceValues.Spaces)]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            [TableServiceUriKey] = endpoint,
        };
        if (mode is not null)
            settings[AuthenticationKey] = mode;
        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle().Which.Should().StartWith(TableServiceUriKey).And.Contain(StorageValidationMessages.HalfAppliedSwitch);
    }

    [Theory]
    [InlineData(KeylessMode, StubHostEnvironment.Production)]
    [InlineData(KeylessMode, StubHostEnvironment.Development)]
    [InlineData(ConnectionStringMode, StubHostEnvironment.Production)]
    public void Endpoint_failures_never_echo_the_configured_value(string mode, string environment)
    {
        var failures = ValidationFailures(
            new()
            {
                [AuthenticationKey] = mode,
                [TableServiceUriKey] = SasMarkerEndpoint,
            },
            environment);

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
        failures.Should().NotContain(f =>
            f.Contains(SyntheticTokenCredential.InertMarker) || f.Contains(SyntheticTableEndpoints.SasSignatureParameter) || f.Contains(KeylessAccount));
    }

    [Theory]
    [InlineData(StorageAuthenticationModes.UndefinedNumberText)]
    [InlineData("-1")]
    [InlineData("-01")]
    public void Undefined_authentication_value_is_rejected_without_echoing_it(string value)
    {
        var failures = ValidationFailures(new() { [AuthenticationKey] = value });

        var failure = failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal)).Which;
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
        var settings = new Dictionary<string, string?> { [AuthenticationKey] = value };
        if (expected == TableStorageAuthentication.SystemAssignedManagedIdentity)
            settings[TableServiceUriKey] = KeylessEndpoint;
        using var provider = BuildProvider(settings);

        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication.Should().Be(expected);
    }

    [Theory]
    [InlineData(SyntheticTokenCredential.InertMarker)]
    [InlineData(SasMarkerEndpoint)]
    [InlineData("1," + SyntheticTokenCredential.InertMarker)]
    [InlineData(StorageAuthenticationModes.NumberWithTrailingNul + SyntheticTokenCredential.InertMarker)]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it(string value)
    {
        using var provider = BuildProvider(new() { [AuthenticationKey] = value });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain(StorageValidationMessages.NotADefinedValue);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(SyntheticTableEndpoints.SasSignatureParameter);
    }

    [Fact]
    public void Comma_combined_authentication_names_are_not_treated_as_identity_mode()
    {
        var failures = ValidationFailures(new()
        {
            [AuthenticationKey] = ConnectionStringMode + "," + KeylessMode,
            [TableServiceUriKey] = KeylessEndpoint,
        });

        failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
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
            [AuthenticationKey] = value,
            [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
        });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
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
            [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
        };
        SelectorShapeSettings.Apply(settings, AuthenticationKey, shape);

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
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
            [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            [TableServiceUriKey + StorageConfigurationKeys.ValueChildSuffix] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AuthenticationKey] = KeylessMode;
        if (withValue)
            settings[TableServiceUriKey] = KeylessEndpoint;

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            TableServiceUriKey + StorageValidationMessages.SectionShapedSuffix);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(KeylessAccount);
    }

    // An explicit null or empty endpoint is an unset endpoint, as before: valid on the connection-string path.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Explicit_null_or_empty_endpoint_on_the_connection_string_path_is_unset(string? endpoint)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [ConnectionNameKey] = SyntheticStorageConnection.DeployedConnectionName,
            [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.DeployedConnectionName)] = DevelopmentStorage,
            [TableServiceUriKey] = endpoint,
        });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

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
            [AuthenticationKey] = KeylessMode,
        });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    [Fact]
    public void Authentication_rules_run_at_host_startup()
    {
        using var provider = BuildProvider(new() { [AuthenticationKey] = KeylessMode });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    private const string LegacyConnectionName = SyntheticStorageConnection.ExampleLegacyName;

    private static ServiceProvider BuildKeylessProvider(SyntheticTokenCredential credential, CapturingLoggerProvider logs) =>
        BuildProvider(
            SyntheticStorageConnection.WithLoopbackShadows(
                new()
                {
                    [AuthenticationKey] = KeylessMode,
                    [TableServiceUriKey] = KeylessEndpoint,
                    [StorageConfigurationKeys.RateLimitRetryAttempts] = SyntheticRateLimitPolicies.SingleAttempt.ToString(CultureInfo.InvariantCulture),
                    [StorageConfigurationKeys.RateLimitJitterMaxMs] = SyntheticRateLimitPolicies.NoJitterMs.ToString(CultureInfo.InvariantCulture),
                    // A test-specific name, shadowed with the deployed name and the default: a regression onto
                    // the legacy path stays on loopback instead of finding a real connection.
                    [ConnectionNameKey] = LegacyConnectionName,
                },
                LegacyConnectionName),
            configure: services =>
            {
                services.AddSingleton(new TableStorageCredential(() => credential));
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            });

    private static IReadOnlyList<string> ValidationFailures(
        Dictionary<string, string?> settings,
        string environment = StubHostEnvironment.Production)
    {
        using var provider = BuildProvider(settings, environment);

        var act = () => provider.GetRequiredService<IOptions<RateLimitOptions>>().Value;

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
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RateLimitTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.TraceId == traceId
                ? ActivitySamplingResult.AllDataAndRecorded
                : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == RateLimitTelemetry.ActivityStoreTryConsume && activity.TraceId == traceId)
                    captured = activity;
            },
        };
        ActivitySource.AddActivityListener(listener);

        var decision = await action();
        return (decision, captured);
    }
}
