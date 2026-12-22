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
    private const string KeylessAccount = "examplerlfake01";
    private const string KeylessEndpoint = "https://" + KeylessAccount + ".table.core.windows.net/";
    private const string SasMarkerEndpoint = KeylessEndpoint + "?sv=2024-01-01&sig=" + SyntheticTokenCredential.InertMarker;
    private const string DevelopmentStorage = "UseDevelopmentStorage=true";
    private const string KeylessMode = "SystemAssignedManagedIdentity";
    private const string RequestFailedReason = "request_failed";
    private const string CleanupTableInitFailedReason = "cleanup_table_init_failed";
    private const string StorageScope = TableStorageCredential.StorageScope;
    private const string AuthenticationKey = RateLimitStorageAuthenticationValidator.StorageAuthenticationKey;
    private const string TableServiceUriKey = RateLimitStorageAuthenticationValidator.StorageTableServiceUriKey;

    private static readonly RateLimitPolicy FailClosedPolicy = new(
        RateLimitPolicyKind.AiToolCalling, RequestsPerMinute: 10, RequestsPerHour: 100, RateLimitFailureMode.FailClosed);

    private static readonly RateLimitPolicy FailOpenPolicy = FailClosedPolicy with
    {
        FailureMode = RateLimitFailureMode.FailOpen,
    };

    [Fact]
    public void Default_settings_keep_the_connection_string_client_and_never_create_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = BuildProvider(
            new() { ["ConnectionStrings:AzureWebJobsStorage"] = DevelopmentStorage },
            Environments.Development,
            configure: services => services.AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker());
            }));

        var client = provider.GetRequiredService<TableServiceClient>();
        var store = provider.GetRequiredService<IRateLimitStore>();

        client.AccountName.Should().Be("devstoreaccount1");
        TableStoreProbe.ProvisioningOf(store).Should().Be(TableProvisioning.CreateIfMissing,
            "the legacy path still creates a missing table, as on a fresh Azurite instance");
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void Connection_string_lookup_order_is_unchanged_ConnectionStrings_then_top_level_then_environment()
    {
        var name = "AB674_RL_LOOKUP_" + Guid.NewGuid().ToString("N");
        try
        {
            Environment.SetEnvironmentVariable(name, SyntheticConnectionString("examplerlenv01"));

            AccountFor(new() { ["ConnectionStrings:" + name] = SyntheticConnectionString("examplerlcs01"), [name] = SyntheticConnectionString("examplerltop01") })
                .Should().Be("examplerlcs01");
            AccountFor(new() { [name] = SyntheticConnectionString("examplerltop01") })
                .Should().Be("examplerltop01");
            AccountFor([]).Should().Be("examplerlenv01");
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        string AccountFor(Dictionary<string, string?> settings)
        {
            settings["RateLimit:StorageConnectionName"] = name;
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
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
                ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
                ["ConnectionStrings:AzureStorageConnection"] = SyntheticStorageConnection.LoopbackOnly,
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
        const string LoopbackOnlyLegacy = SyntheticStorageConnection.LoopbackOnly;
        var credential = SyntheticTokenCredential.FailingWithMarker();
        RecordingConfigurationSource? reads = null;
        using var provider = BuildProvider(
            new()
            {
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
                ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
                ["ConnectionStrings:AzureStorageConnection"] = LoopbackOnlyLegacy,
                ["AzureStorageConnection"] = LoopbackOnlyLegacy,
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => credential)),
            source: values => reads = new RecordingConfigurationSource(values));

        provider.GetRequiredService<IStartupValidator>().Validate();
        var store = provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync("user-hash", FailClosedPolicy, CancellationToken.None);
        var deleted = await store.CleanupExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        deleted.Should().Be(0);
        credential.Calls.Should().BeGreaterThan(0, "the failures must come from the identity path");
        reads!.Keys.Should().Contain("RateLimit:StorageTableServiceUri", "the spy must observe the keyless lookups")
            .And.NotContain(key => key.EndsWith("AzureStorageConnection", StringComparison.OrdinalIgnoreCase),
                "identity mode must never look up a connection string, even one that is available");
    }

    [Fact]
    public void Keyless_mode_needs_no_connection_string_setting_and_ignores_the_connection_name()
    {
        using var provider = BuildProvider(
            new()
            {
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
                ["RateLimit:StorageConnectionName"] = "",
            },
            configure: services => services.AddSingleton(new TableStorageCredential(() => SyntheticTokenCredential.NeverCalled())));

        var client = provider.GetRequiredService<TableServiceClient>();

        client.AccountName.Should().Be(KeylessAccount);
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
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
            },
            configure: services => services.AddSingleton<TokenCredential>(sentinel));

        provider.GetRequiredService<TableServiceClient>();
        var credential = provider.GetRequiredService<TableStorageCredential>();

        TableStorageCredentialProbe.IsInnerCreated(credential).Should().BeFalse(
            "building the keyless client must not create the identity client");
        sentinel.Calls.Should().Be(0);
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
            () => store.TryConsumeAsync("user-hash", policy, CancellationToken.None));

        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        credential.Calls.Should().BeInRange(1, 2,
            "at most one token request per parallel counter read (minute and hour); the sanitized failure is not retried");
        credential.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(scope => scope == StorageScope);
        activity.Should().NotBeNull();
        activity!.StatusDescription.Should().Be(RequestFailedReason,
            "identity mode must skip CreateIfNotExists, so the first failure is a data request, not table init");
        activity.GetTagItem(RateLimitTelemetry.ErrorTypeTag).Should().Be(nameof(RequestFailedException));
        logs.Entries.Should().Contain(entry => entry.Contains(TableStorageCredential.TokenUnavailableMessage));
        logs.Entries.Should().NotContain(entry => entry.Contains(SyntheticTokenCredential.InertMarker));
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

        var act = () => store.TryConsumeAsync("user-hash", FailOpenPolicy, cts.Token);

        var thrown = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        // Azure.Core's shared token cache hands every waiter its own TaskCanceledException, so the
        // token on it is SDK-owned; callers (RateLimitMiddleware, ExceptionMiddleware) catch any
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
            () => store.TryConsumeAsync("user-hash", FailClosedPolicy, CancellationToken.None));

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
        logs.Entries.Should().Contain(entry => entry.Contains(TableStorageCredential.TokenUnavailableMessage));
        logs.Entries.Should().NotContain(entry => entry.Contains(SyntheticTokenCredential.InertMarker));
    }

    [Fact]
    public void Keyless_mode_without_an_endpoint_fails_validation()
    {
        var failures = ValidationFailures(new() { ["RateLimit:StorageAuthentication"] = KeylessMode });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    [Fact]
    public void Keyless_mode_is_rejected_in_Development()
    {
        var failures = ValidationFailures(
            new()
            {
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
            },
            Environments.Development);

        failures.Should().Contain(f =>
            f.StartsWith(AuthenticationKey, StringComparison.Ordinal) && f.Contains("Development"));
    }

    [Fact]
    public void Connection_string_mode_with_an_endpoint_is_rejected_as_a_half_switch()
    {
        var failures = ValidationFailures(new()
        {
            ["RateLimit:StorageAuthentication"] = "ConnectionString",
            ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
        });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    // Only null or empty is unset; a white-space-only endpoint is an incomplete setting, not a default.
    [Theory]
    [InlineData(null, " ")]
    [InlineData(null, "\t\r\n")]
    [InlineData("ConnectionString", "   ")]
    public void White_space_only_endpoint_on_the_connection_string_path_fails_startup_validation(string? mode, string endpoint)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
            [TableServiceUriKey] = endpoint,
        };
        if (mode is not null)
            settings[AuthenticationKey] = mode;
        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle().Which.Should().StartWith(TableServiceUriKey).And.Contain("half-applied switch");
    }

    [Theory]
    [InlineData(KeylessMode, "Production")]
    [InlineData(KeylessMode, "Development")]
    [InlineData("ConnectionString", "Production")]
    public void Endpoint_failures_never_echo_the_configured_value(string mode, string environment)
    {
        var failures = ValidationFailures(
            new()
            {
                ["RateLimit:StorageAuthentication"] = mode,
                ["RateLimit:StorageTableServiceUri"] = SasMarkerEndpoint,
            },
            environment);

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
        failures.Should().NotContain(f =>
            f.Contains(SyntheticTokenCredential.InertMarker) || f.Contains("sig=") || f.Contains(KeylessAccount));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("-01")]
    public void Undefined_authentication_value_is_rejected_without_echoing_it(string value)
    {
        var failures = ValidationFailures(new() { ["RateLimit:StorageAuthentication"] = value });

        var failure = failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal)).Which;
        failure.Should().Contain("not a defined value").And.NotContain(value);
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
        var settings = new Dictionary<string, string?> { ["RateLimit:StorageAuthentication"] = value };
        if (expected == TableStorageAuthentication.SystemAssignedManagedIdentity)
            settings["RateLimit:StorageTableServiceUri"] = KeylessEndpoint;
        using var provider = BuildProvider(settings);

        provider.GetRequiredService<IOptions<RateLimitOptions>>().Value.StorageAuthentication.Should().Be(expected);
    }

    [Theory]
    [InlineData(SyntheticTokenCredential.InertMarker)]
    [InlineData("https://example.table.core.windows.net/?sv=2024-01-01&sig=" + SyntheticTokenCredential.InertMarker)]
    [InlineData("1," + SyntheticTokenCredential.InertMarker)]
    [InlineData("1\u0000" + SyntheticTokenCredential.InertMarker)]
    public void Unrecognized_authentication_text_fails_startup_validation_without_echoing_it(string value)
    {
        using var provider = BuildProvider(new() { ["RateLimit:StorageAuthentication"] = value });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain("sig=");
    }

    [Fact]
    public void Comma_combined_authentication_names_are_not_treated_as_identity_mode()
    {
        var failures = ValidationFailures(new()
        {
            ["RateLimit:StorageAuthentication"] = "ConnectionString," + KeylessMode,
            ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
        });

        failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
    }

    // Only an absent setting means ConnectionString; an explicit blank or malformed selector is an
    // incomplete setting and must fail startup instead of silently selecting the connection string.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1\u0000")]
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
            ["RateLimit:StorageAuthentication"] = value,
            ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
        });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>().Which.Failures
            .Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
            .Which.Should().Contain("not a defined value");
    }

    // The binder does not call the converter for an explicit null or a section with child keys,
    // so these shapes are detected separately and rejected like any other malformed selector.
    [Theory]
    [InlineData("null")]
    [InlineData("child")]
    [InlineData("value-and-child")]
    public void Explicit_null_or_object_shaped_authentication_fails_startup_validation(string shape)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
        };
        switch (shape)
        {
            case "null":
                settings[AuthenticationKey] = null;
                break;
            case "child":
                settings[AuthenticationKey + ":Mode"] = SyntheticTokenCredential.InertMarker;
                break;
            default:
                settings[AuthenticationKey] = "ConnectionString";
                settings[AuthenticationKey + ":Mode"] = SyntheticTokenCredential.InertMarker;
                break;
        }

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle(f => f.StartsWith(AuthenticationKey, StringComparison.Ordinal))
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
        var settings = new Dictionary<string, string?>
        {
            ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
            [TableServiceUriKey + ":Value"] = SyntheticTokenCredential.InertMarker,
        };
        if (keyless)
            settings[AuthenticationKey] = KeylessMode;
        if (withValue)
            settings[TableServiceUriKey] = KeylessEndpoint;

        using var provider = BuildProvider(settings);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var thrown = act.Should().Throw<OptionsValidationException>().Which;
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            TableServiceUriKey + " must be a single value, not a section with child keys. The configured value is not shown.");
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
            ["RateLimit:StorageConnectionName"] = "AzureStorageConnection",
            ["ConnectionStrings:AzureStorageConnection"] = DevelopmentStorage,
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
            ["RateLimit:Enabled"] = "false",
            ["RateLimit:StorageAuthentication"] = KeylessMode,
        });

        failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    [Fact]
    public void Authentication_rules_run_at_host_startup()
    {
        using var provider = BuildProvider(new() { ["RateLimit:StorageAuthentication"] = KeylessMode });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().Contain(f => f.StartsWith(TableServiceUriKey, StringComparison.Ordinal));
    }

    private static string SyntheticConnectionString(string account) =>
        $"DefaultEndpointsProtocol=https;AccountName={account};AccountKey={Convert.ToBase64String(new byte[32])};EndpointSuffix=core.windows.net";

    private const string LegacyConnectionName = "ExampleLegacy";

    private static ServiceProvider BuildKeylessProvider(SyntheticTokenCredential credential, CapturingLoggerProvider logs) =>
        BuildProvider(
            new()
            {
                ["RateLimit:StorageAuthentication"] = KeylessMode,
                ["RateLimit:StorageTableServiceUri"] = KeylessEndpoint,
                ["RateLimit:RetryAttempts"] = "1",
                ["RateLimit:JitterMaxMs"] = "0",
                // Never the AzureWebJobsStorage default: a regression onto the legacy path must not
                // find a real connection in the process environment.
                ["RateLimit:StorageConnectionName"] = LegacyConnectionName,
                ["ConnectionStrings:" + LegacyConnectionName] = SyntheticStorageConnection.LoopbackOnly,
            },
            configure: services =>
            {
                services.AddSingleton(new TableStorageCredential(() => credential));
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            });

    private static IReadOnlyList<string> ValidationFailures(
        Dictionary<string, string?> settings,
        string environment = "Production")
    {
        using var provider = BuildProvider(settings, environment);

        var act = () => provider.GetRequiredService<IOptions<RateLimitOptions>>().Value;

        return act.Should().Throw<OptionsValidationException>().Which.Failures.ToList();
    }

    private static ServiceProvider BuildProvider(
        Dictionary<string, string?> settings,
        string environment = "Production",
        Action<IServiceCollection>? configure = null,
        Func<Dictionary<string, string?>, IConfigurationSource>? source = null)
    {
        var values = new Dictionary<string, string?>
        {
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
        services.AddRajFinancialRateLimit(configuration);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        return services.BuildServiceProvider();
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
