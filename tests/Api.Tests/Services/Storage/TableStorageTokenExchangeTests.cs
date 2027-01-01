using System.ClientModel;
using System.ClientModel.Primitives;
using System.Globalization;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Middleware.RateLimit;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Api.Tests.Services.RateLimit;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// AB#674 D2: while AZURE_FEDERATED_TOKEN_FILE is set, Azure.Core's system-assigned
/// <c>ManagedIdentityCredential</c> can exchange a workload-identity token instead of using the
/// system-assigned identity, so the keyless path refuses: startup validation rejects the keyless mode when the
/// variable is set as the host starts, and the credential refuses every token request while it is set. A
/// configuration reload does not re-check the variable at validation (each validator reads it once, when the options
/// system creates it). The hosts here make any read of the options through <see cref="IOptions{TOptions}"/> fail, so
/// the factories are shown to read the monitor. The variable is process-wide, so these tests run alone and restore it.
/// Credentials are synthetic and endpoints fictitious; nothing contacts an identity endpoint or sends a request.
/// </summary>
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class TableStorageTokenExchangeTests : IDisposable
{
    private const string TOKEN_FILE_VARIABLE = TableStoreFailures.FederatedTokenFileVariable;
    private const string TOKEN_FILE_VALUE = KeylessCredentialInputs.TokenFilePath;
    private const string STORAGE_SCOPE_NAME = KeylessCredentialInputs.StorageScope;
    private const string KEYLESS_MODE = StorageAuthenticationModes.SystemAssignedManagedIdentity;
    private const string LEGACY_CONNECTION_NAME = SyntheticStorageConnection.ExampleLegacyName;
    private const string FAILS_BEFORE_CREATING_THE_IDENTITY = "the credential fails the request before it creates the identity";
    private const string FAILS_BEFORE_CALLING_THE_IDENTITY = "the credential fails the request before it calls the identity";
    private const int RELOADED_PREMIUM_REQUESTS_PER_MINUTE = 61;
    private const string RELOADED_CONFIRM_TABLE = "ReloadedConfirmTokens";
    private const string INVALID_REQUESTS_PER_MINUTE = "0";
    private const string INVALID_TABLE_NAME = SyntheticTableNames.Malformed;
    private const string SAS_RATE_LIMIT_ENDPOINT = SyntheticTableEndpoints.RateLimit + SyntheticTableEndpoints.SasMarkerQuery;
    private const string SAS_CONFIRM_ENDPOINT = SyntheticTableEndpoints.Confirm + SyntheticTableEndpoints.SasMarkerQuery;

    private static readonly TokenRequestContext StorageScope = new([STORAGE_SCOPE_NAME]);

    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    public static TheoryData<string> SetValues => new() { TOKEN_FILE_VALUE, WhiteSpaceValues.Space };

    [Theory]
    [MemberData(nameof(SetValues))]
    public async Task The_credential_refuses_every_storage_token_request_without_creating_the_identity(string value)
    {
        var creations = 0;
        var credential = new TableStorageCredential(() =>
        {
            Interlocked.Increment(ref creations);
            return SyntheticTokenCredential.NeverCalled();
        });
        AuthenticationTokenProvider provider = credential;
        var options = new GetTokenOptions(
            new Dictionary<string, object> { [GetTokenOptions.ScopesPropertyName] = new[] { STORAGE_SCOPE_NAME } });
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, value);

        var actAsync = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);
        var act = () => credential.GetToken(StorageScope, CancellationToken.None);
        var optionsActAsync = async () => await provider.GetTokenAsync(options, CancellationToken.None);
        var optionsAct = () => provider.GetToken(options, CancellationToken.None);

        AssertRefused((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertRefused(act.Should().ThrowExactly<RequestFailedException>().Which);
        AssertRefused((await optionsActAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertRefused(optionsAct.Should().ThrowExactly<RequestFailedException>().Which);
        creations.Should().Be(0, FAILS_BEFORE_CREATING_THE_IDENTITY);
    }

    [Fact]
    public async Task The_credential_checks_the_variable_on_every_token_request()
    {
        var expected = new AccessToken(SyntheticTokenCredential.AccessTokenValue, DateTimeOffset.UtcNow.AddMinutes(5));
        var inner = new SyntheticTokenCredential(_ => expected);
        var credential = new TableStorageCredential(() => inner);

        (await credential.GetTokenAsync(StorageScope, CancellationToken.None)).Should().Be(expected);

        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        var refusedAsync = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);
        var refused = () => credential.GetToken(StorageScope, CancellationToken.None);
        AssertRefused((await refusedAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertRefused(refused.Should().ThrowExactly<RequestFailedException>().Which);
        inner.Calls.Should().Be(1, "no identity is asked while the variable is set");

        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, null);
        var cleared = () => credential.GetToken(StorageScope, CancellationToken.None);
        cleared.Should().NotThrow().Which.Should().Be(expected);
        inner.Calls.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(SetValues))]
    public void Keyless_rate_limit_storage_fails_startup_validation_while_the_variable_is_set(string value)
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, value);
        using var host = BuildRateLimitHost(KeylessRateLimitSettings(), SyntheticTokenCredential.NeverCalled());

        var act = host.Services.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        AssertRejectedAtStartup(
            act.Should().Throw<OptionsValidationException>().Which,
            StorageConfigurationKeys.RateLimitAuthentication,
            StorageConfigurationKeys.RateLimitTableServiceUri);
    }

    [Theory]
    [MemberData(nameof(SetValues))]
    public void Keyless_confirm_storage_fails_startup_validation_while_the_variable_is_set(string value)
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, value);
        using var host = BuildConfirmHost(SyntheticTokenCredential.NeverCalled());

        var act = host.Services.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        AssertRejectedAtStartup(
            act.Should().Throw<OptionsValidationException>().Which,
            StorageConfigurationKeys.ConfirmAuthentication,
            StorageConfigurationKeys.ConfirmTableServiceUri);
    }

    [Fact]
    public void The_connection_string_path_is_unaffected_by_the_variable()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        using var host = BuildRateLimitHost(
            new()
            {
                [StorageConfigurationKeys.ConnectionString(SyntheticStorageConnection.RateLimitDefaultConnectionName)] =
                    SyntheticStorageConnection.DevelopmentStorage,
            },
            credential: null,
            StubHostEnvironment.Development);

        host.Services.GetRequiredService<IStartupValidator>().Validate();

        host.Services.GetRequiredService<TableServiceClient>().AccountName
            .Should().Be(SyntheticStorageConnection.DevelopmentStorageAccount);
    }

    // storeResolvedFirst = false: the store is first built after the variable appears, from the options startup
    // validated, and refuses at its first token request, so its failure mode still applies.
    [Theory]
    [InlineData(RateLimitFailureMode.FailClosed, true)]
    [InlineData(RateLimitFailureMode.FailOpen, true)]
    [InlineData(RateLimitFailureMode.FailClosed, false)]
    [InlineData(RateLimitFailureMode.FailOpen, false)]
    public async Task A_keyless_rate_limit_store_applies_its_failure_mode_when_the_variable_appears_after_startup(
        RateLimitFailureMode failureMode, bool storeResolvedFirst)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        var logs = new CapturingLoggerProvider();
        using var host = BuildRateLimitHost(KeylessRateLimitSettings(), inner, logs: logs);
        var provider = host.Services;
        provider.GetRequiredService<IStartupValidator>().Validate();
        var resolvedFirst = storeResolvedFirst ? provider.GetRequiredService<IRateLimitStore>() : null;
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        var store = resolvedFirst ?? provider.GetRequiredService<IRateLimitStore>();

        var decision = await store.TryConsumeAsync(
            SyntheticStoreInputs.UserHash, SyntheticRateLimitPolicies.For(failureMode), CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        inner.Calls.Should().Be(0, FAILS_BEFORE_CALLING_THE_IDENTITY);
        WorkloadIdentityRefusal.AssertOnlyRefusalsLogged(logs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_keyless_confirm_store_fails_closed_when_the_variable_appears_after_startup(bool storeResolvedFirst)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        var logs = new CapturingLoggerProvider();
        using var host = BuildConfirmHost(inner, logs);
        var provider = host.Services;
        provider.GetRequiredService<IStartupValidator>().Validate();
        KeylessConfirmFallback.Name(provider, LEGACY_CONNECTION_NAME);
        var resolvedFirst = storeResolvedFirst ? provider.GetRequiredService<IConfirmationTokenStore>() : null;
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        var store = resolvedFirst ?? provider.GetRequiredService<IConfirmationTokenStore>();

        var issue = () => SyntheticConfirmRequests.IssueAsync(store);
        var claim = () => SyntheticConfirmRequests.ClaimAsync(store);

        AssertConfirmStoreRefused((await issue.Should().ThrowExactlyAsync<InvalidOperationException>()).Which);
        AssertConfirmStoreRefused((await claim.Should().ThrowExactlyAsync<InvalidOperationException>()).Which);
        inner.Calls.Should().Be(0, FAILS_BEFORE_CALLING_THE_IDENTITY);
        WorkloadIdentityRefusal.AssertOnlyRefusalsLogged(logs);
    }

    // Reload = A: startup validation read the variable once for this host, so a reload validates the ordinary
    // settings and is applied, while every storage token request still refuses. storeResolvedFirst = false resolves
    // the store only after the reload. The store's own failure is that refusal: with only the variable cleared, the
    // same store's next request reaches the identity.
    [Theory]
    [InlineData(RateLimitFailureMode.FailClosed, true)]
    [InlineData(RateLimitFailureMode.FailOpen, true)]
    [InlineData(RateLimitFailureMode.FailClosed, false)]
    [InlineData(RateLimitFailureMode.FailOpen, false)]
    public async Task A_rate_limit_reload_after_the_variable_appears_is_applied_while_storage_tokens_are_refused(
        RateLimitFailureMode failureMode, bool storeResolvedFirst)
    {
        var inner = SyntheticTokenCredential.FailingWithMarker();
        using var host = BuildRateLimitHost(KeylessRateLimitSettings(), inner);
        var provider = host.Services;
        provider.GetRequiredService<IStartupValidator>().Validate();
        var resolvedFirst = storeResolvedFirst ? provider.GetRequiredService<IRateLimitStore>() : null;
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);

        host.Reload(
            (StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute,
                RELOADED_PREMIUM_REQUESTS_PER_MINUTE.ToString(CultureInfo.InvariantCulture)),
            (StorageConfigurationKeys.RateLimitPremiumFailureMode, failureMode.ToString()));
        var policy = provider.GetRequiredService<IRateLimitPolicyResolver>().Resolve(AiToolCallingInvocation()).Policy;
        var store = resolvedFirst ?? provider.GetRequiredService<IRateLimitStore>();
        var decision = await store.TryConsumeAsync(SyntheticStoreInputs.UserHash, policy, CancellationToken.None);

        policy.RequestsPerMinute.Should().Be(RELOADED_PREMIUM_REQUESTS_PER_MINUTE, "the reloaded policy was validated and applied");
        policy.FailureMode.Should().Be(failureMode);
        decision.StoreUnavailable.Should().BeTrue();
        decision.Allowed.Should().Be(failureMode == RateLimitFailureMode.FailOpen);
        await AssertHostCredentialRefusesAsync(provider);
        inner.Calls.Should().Be(0, FAILS_BEFORE_CALLING_THE_IDENTITY);

        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, null);
        var withoutTheVariable = await store.TryConsumeAsync(SyntheticStoreInputs.UserHash, policy, CancellationToken.None);

        withoutTheVariable.StoreUnavailable.Should().BeTrue("the synthetic identity fails");
        inner.Calls.Should().BeGreaterThan(0, "the store's earlier failure was the refusal on its own token request");
        host.Reads.AssertNoConnectionStringLookups(
            StorageConfigurationKeys.RateLimitTableServiceUri, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_confirm_reload_after_the_variable_appears_is_applied_while_the_store_fails_closed(bool storeResolvedFirst)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        using var host = BuildConfirmHost(inner);
        var provider = host.Services;
        provider.GetRequiredService<IStartupValidator>().Validate();
        KeylessConfirmFallback.Name(provider, LEGACY_CONNECTION_NAME);
        var resolvedFirst = storeResolvedFirst ? provider.GetRequiredService<IConfirmationTokenStore>() : null;
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);

        host.Reload((StorageConfigurationKeys.ConfirmTableName, RELOADED_CONFIRM_TABLE));
        provider.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage.TableName
            .Should().Be(RELOADED_CONFIRM_TABLE, "the reloaded settings were validated and applied");
        // The reload replaced the validated options, so name the connection on the new value too.
        KeylessConfirmFallback.Name(provider, LEGACY_CONNECTION_NAME);
        var store = resolvedFirst ?? provider.GetRequiredService<IConfirmationTokenStore>();

        var issue = () => SyntheticConfirmRequests.IssueAsync(store);
        var claim = () => SyntheticConfirmRequests.ClaimAsync(store);

        AssertConfirmStoreRefused((await issue.Should().ThrowExactlyAsync<InvalidOperationException>()).Which);
        AssertConfirmStoreRefused((await claim.Should().ThrowExactlyAsync<InvalidOperationException>()).Which);
        await AssertHostCredentialRefusesAsync(provider);
        inner.Calls.Should().Be(0, FAILS_BEFORE_CALLING_THE_IDENTITY);
        host.Reads.AssertNoConnectionStringLookups(
            StorageConfigurationKeys.ConfirmTableServiceUri, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    // An invalid reload still fails ordinary validation, and with the variable set it reports only the ordinary
    // failure: the reload does not re-check the variable. The endpoint rows reach the validator that holds the startup
    // check, so it must validate every reload, not reuse its startup result.
    public static TheoryData<string, string, bool> InvalidRateLimitReloads => new()
    {
        { StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute, INVALID_REQUESTS_PER_MINUTE, true },
        { StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute, INVALID_REQUESTS_PER_MINUTE, false },
        { StorageConfigurationKeys.RateLimitTableServiceUri, SAS_RATE_LIMIT_ENDPOINT, true },
        { StorageConfigurationKeys.RateLimitTableServiceUri, SAS_RATE_LIMIT_ENDPOINT, false },
    };

    public static TheoryData<string, string, bool> InvalidConfirmReloads => new()
    {
        { StorageConfigurationKeys.ConfirmTableName, INVALID_TABLE_NAME, true },
        { StorageConfigurationKeys.ConfirmTableName, INVALID_TABLE_NAME, false },
        { StorageConfigurationKeys.ConfirmTableServiceUri, SAS_CONFIRM_ENDPOINT, true },
        { StorageConfigurationKeys.ConfirmTableServiceUri, SAS_CONFIRM_ENDPOINT, false },
    };

    [Theory]
    [MemberData(nameof(InvalidRateLimitReloads))]
    public void An_invalid_rate_limit_reload_still_fails_ordinary_validation(string key, string value, bool variableSet)
    {
        using var host = BuildRateLimitHost(KeylessRateLimitSettings(), SyntheticTokenCredential.NeverCalled());
        host.Services.GetRequiredService<IStartupValidator>().Validate();
        if (variableSet)
            Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);

        var reload = host.Invoking(h => h.Reload((key, value)));
        var current = host.Invoking(h => h.Services.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue);

        AssertOnlyOrdinaryFailure(ReloadFailure(reload), key);
        AssertOnlyOrdinaryFailure(current.Should().Throw<OptionsValidationException>().Which, key);
    }

    [Theory]
    [MemberData(nameof(InvalidConfirmReloads))]
    public void An_invalid_confirm_reload_still_fails_ordinary_validation(string key, string value, bool variableSet)
    {
        using var host = BuildConfirmHost(SyntheticTokenCredential.NeverCalled());
        host.Services.GetRequiredService<IStartupValidator>().Validate();
        if (variableSet)
            Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);

        var reload = host.Invoking(h => h.Reload((key, value)));
        var current = host.Invoking(h => h.Services.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue);

        AssertOnlyOrdinaryFailure(ReloadFailure(reload), key);
        AssertOnlyOrdinaryFailure(current.Should().Throw<OptionsValidationException>().Which, key);
    }

    // The startup check belongs to each host's validators, not to the process: a host started after the variable
    // appears is rejected at its own startup, while a host that started before it still accepts a valid reload.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_host_reads_the_variable_at_its_own_startup(bool confirmStore)
    {
        using var before = BuildKeylessHost(confirmStore);
        before.Services.GetRequiredService<IStartupValidator>().Validate();
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        using var during = BuildKeylessHost(confirmStore);

        var duringStartup = during.Services.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate());

        AssertRejectedAtStartup(
            duringStartup.Should().Throw<OptionsValidationException>().Which,
            confirmStore ? StorageConfigurationKeys.ConfirmAuthentication : StorageConfigurationKeys.RateLimitAuthentication,
            confirmStore ? StorageConfigurationKeys.ConfirmTableServiceUri : StorageConfigurationKeys.RateLimitTableServiceUri);
        ReloadKeylessHost(before, confirmStore);

        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, null);
        using var after = BuildKeylessHost(confirmStore);
        after.Services.Invoking(p => p.GetRequiredService<IStartupValidator>().Validate()).Should().NotThrow();
    }

    // The chat client factory is built by the first Ask. A first Ask after the variable appears, with or without a
    // reload in between, resolves the factory: it reads the options through the monitor, whose value startup
    // validation or the latest reload validated, and nothing re-checks the variable (BaseServices makes any IOptions
    // read fail). The keyless confirm store still looks up no connection string and refuses storage tokens.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_chat_client_factory_first_resolved_after_the_variable_appears_resolves_and_the_confirm_store_still_refuses(
        bool reloaded)
    {
        var inner = SyntheticTokenCredential.NeverCalled();
        using var host = BuildConfirmHost(inner);
        var provider = host.Services;
        provider.GetRequiredService<IStartupValidator>().Validate();
        KeylessConfirmFallback.Name(provider, LEGACY_CONNECTION_NAME);
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);
        if (reloaded)
        {
            host.Reload((StorageConfigurationKeys.ConfirmTableName, RELOADED_CONFIRM_TABLE));
            // The reload replaced the validated options, so name the connection on the new value too.
            KeylessConfirmFallback.Name(provider, LEGACY_CONNECTION_NAME);
        }

        provider.Invoking(p => p.GetRequiredService<IChatClientFactory>()).Should().NotThrow();

        var store = provider.GetRequiredService<IConfirmationTokenStore>();
        var issue = () => SyntheticConfirmRequests.IssueAsync(store);
        AssertConfirmStoreRefused((await issue.Should().ThrowExactlyAsync<InvalidOperationException>()).Which);
        inner.Calls.Should().Be(0, FAILS_BEFORE_CALLING_THE_IDENTITY);
        host.Reads.AssertNoConnectionStringLookups(
            StorageConfigurationKeys.ConfirmTableServiceUri, SyntheticStorageConnection.ShadowedNames(LEGACY_CONNECTION_NAME));
    }

    // The scope check runs first, so a request for any other scope fails as unavailable, not as the refusal,
    // whether or not the variable is set.
    [Theory]
    [MemberData(nameof(TableStorageCredentialTests.NonStorageScopes), MemberType = typeof(TableStorageCredentialTests))]
    public async Task A_non_storage_scope_fails_as_unavailable_before_the_variable_is_checked(string[] scopes)
    {
        var creations = 0;
        var credential = new TableStorageCredential(() =>
        {
            Interlocked.Increment(ref creations);
            return SyntheticTokenCredential.NeverCalled();
        });
        AuthenticationTokenProvider provider = credential;
        var context = new TokenRequestContext(scopes);
        var options = new GetTokenOptions(new Dictionary<string, object> { [GetTokenOptions.ScopesPropertyName] = scopes });
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, TOKEN_FILE_VALUE);

        var actAsync = async () => await credential.GetTokenAsync(context, CancellationToken.None);
        var act = () => credential.GetToken(context, CancellationToken.None);
        var optionsActAsync = async () => await provider.GetTokenAsync(options, CancellationToken.None);
        var optionsAct = () => provider.GetToken(options, CancellationToken.None);

        AssertUnavailable((await actAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertUnavailable(act.Should().ThrowExactly<RequestFailedException>().Which);
        AssertUnavailable((await optionsActAsync.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
        AssertUnavailable(optionsAct.Should().ThrowExactly<RequestFailedException>().Which);
        creations.Should().Be(0, FAILS_BEFORE_CREATING_THE_IDENTITY);
    }

    private static void AssertRefused(RequestFailedException thrown) => WorkloadIdentityRefusal.AssertShape(thrown);

    private static void AssertUnavailable(RequestFailedException thrown) =>
        SanitizedTokenFailure.Matches(thrown).Should().BeTrue("the scope check runs before the variable is checked");

    private static void AssertConfirmStoreRefused(Exception thrown) =>
        WorkloadIdentityRefusal.AssertShape(ConfirmStoreUnavailable.InnerFailureOf(thrown));

    private static async Task AssertHostCredentialRefusesAsync(IServiceProvider provider)
    {
        var credential = provider.GetRequiredService<TableStorageCredential>();
        var request = async () => await credential.GetTokenAsync(StorageScope, CancellationToken.None);
        AssertRefused((await request.Should().ThrowExactlyAsync<RequestFailedException>()).Which);
    }

    // The options monitor re-validates inside the configuration's change callback, so an invalid reload surfaces
    // from Reload as the callback's exception.
    private static OptionsValidationException ReloadFailure(Action reload) =>
        reload.Should().Throw<AggregateException>().Which.InnerExceptions
            .Should().ContainSingle().Which.Should().BeOfType<OptionsValidationException>().Subject;

    private static void AssertOnlyOrdinaryFailure(OptionsValidationException thrown, string key)
    {
        thrown.Failures.Should().ContainSingle().Which.Should().StartWith(key + " ").And.NotContain(TOKEN_FILE_VARIABLE);
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static void AssertRejectedAtStartup(OptionsValidationException thrown, string authenticationKey, string tableServiceUriKey)
    {
        thrown.Failures.Should().ContainSingle().Which.Should().Be(
            TableStoreFailures.WorkloadIdentityRejectedAtStartup(authenticationKey, tableServiceUriKey));
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }

    private static Dictionary<string, string?> KeylessRateLimitSettings() =>
        SyntheticStorageConnection.WithLoopbackShadows(
            new()
            {
                [StorageConfigurationKeys.RateLimitAuthentication] = KEYLESS_MODE,
                [StorageConfigurationKeys.RateLimitTableServiceUri] = SyntheticTableEndpoints.RateLimit,
                [StorageConfigurationKeys.RateLimitRetryAttempts] =
                    SyntheticRateLimitPolicies.SingleAttempt.ToString(CultureInfo.InvariantCulture),
                [StorageConfigurationKeys.RateLimitJitterMaxMs] =
                    SyntheticRateLimitPolicies.NoJitterMs.ToString(CultureInfo.InvariantCulture),
                [StorageConfigurationKeys.RateLimitConnectionName] = LEGACY_CONNECTION_NAME,
            },
            LEGACY_CONNECTION_NAME);

    private static TestHost BuildKeylessHost(bool confirmStore) =>
        confirmStore
            ? BuildConfirmHost(SyntheticTokenCredential.NeverCalled())
            : BuildRateLimitHost(KeylessRateLimitSettings(), SyntheticTokenCredential.NeverCalled());

    // Reloads one ordinary setting and shows the reloaded value was validated and applied.
    private static void ReloadKeylessHost(TestHost host, bool confirmStore)
    {
        if (confirmStore)
        {
            host.Reload((StorageConfigurationKeys.ConfirmTableName, RELOADED_CONFIRM_TABLE));
            host.Services.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage.TableName
                .Should().Be(RELOADED_CONFIRM_TABLE);
            return;
        }

        host.Reload((StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute,
            RELOADED_PREMIUM_REQUESTS_PER_MINUTE.ToString(CultureInfo.InvariantCulture)));
        host.Services.GetRequiredService<IRateLimitPolicyResolver>().Resolve(AiToolCallingInvocation())
            .Policy.RequestsPerMinute.Should().Be(RELOADED_PREMIUM_REQUESTS_PER_MINUTE);
    }

    // An invocation of an AI tool-calling function with no subscription tier, which the resolver treats as Premium.
    private static TestFunctionContext AiToolCallingInvocation() => new()
    {
        FunctionDefinitionValue = Mock.Of<FunctionDefinition>(definition =>
            definition.Name == nameof(AiToolCallingTarget)
            && definition.EntryPoint == typeof(AiToolCallingTarget).FullName + "." + nameof(AiToolCallingTarget.Endpoint)),
    };

    private static TestHost BuildRateLimitHost(
        Dictionary<string, string?> settings,
        SyntheticTokenCredential? credential,
        string environment = StubHostEnvironment.Production,
        CapturingLoggerProvider? logs = null)
    {
        var values = new Dictionary<string, string?>(RequiredRateLimitSettings.PremiumAiTierPolicy);
        foreach (var (key, value) in settings)
            values[key] = value;

        var reads = new RecordingConfigurationSource(values);
        var configuration = new ConfigurationBuilder().Add(reads).Build();
        var services = BaseServices(configuration, credential, environment, logs);
        var testCredential = TestCredentialRegistration.Find(services);
        services.AddRajFinancialRateLimit(configuration);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        return new TestHost(services.BuildServiceProvider(), configuration, reads);
    }

    private static TestHost BuildConfirmHost(SyntheticTokenCredential credential, CapturingLoggerProvider? logs = null)
    {
        var values = new Dictionary<string, string?>(RequiredRateLimitSettings.PremiumAiTierPolicy)
        {
            [StorageConfigurationKeys.ConfirmStorageType] = nameof(AiConfirmTokenStorageType.Azure),
            [StorageConfigurationKeys.ConfirmAuthentication] = KEYLESS_MODE,
            [StorageConfigurationKeys.ConfirmTableServiceUri] = SyntheticTableEndpoints.Confirm,
        };
        foreach (var (key, value) in RequiredAiSettings.AnthropicProvider)
            values[key] = value;
        SyntheticStorageConnection.WithLoopbackShadows(values, LEGACY_CONNECTION_NAME);

        var reads = new RecordingConfigurationSource(values);
        var configuration = new ConfigurationBuilder().Add(reads).Build();
        var services = BaseServices(configuration, credential, StubHostEnvironment.Production, logs);
        var testCredential = TestCredentialRegistration.Find(services);
        services.AddRajFinancialAi(configuration);
        TestCredentialRegistration.AssertStillWins(services, testCredential);
        return new TestHost(services.BuildServiceProvider(), configuration, reads);
    }

    private static ServiceCollection BaseServices(
        IConfiguration configuration, SyntheticTokenCredential? credential, string environment, CapturingLoggerProvider? logs)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(environment));
        services.AddLogging(builder =>
        {
            if (logs is not null)
                builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs);
        });
        if (credential is not null)
            services.AddSingleton(new TableStorageCredential(() => credential));
        // The store and chat client factories read their options through the monitor, whose value startup or the
        // latest reload validated. An exact registration wins over the open IOptions<> one, so a factory that read
        // IOptions instead fails here. Only the connection-string rate-limit client still reads
        // IOptions<RateLimitOptions>, as before AB#674, so that double is registered only for keyless hosts.
        services.AddSingleton<IOptions<AiOptions>>(new UnreadOptions<AiOptions>());
        if (credential is not null)
            services.AddSingleton<IOptions<RateLimitOptions>>(new UnreadOptions<RateLimitOptions>());
        return services;
    }

    private sealed class UnreadOptions<T> : IOptions<T>
        where T : class
    {
        public T Value => throw new InvalidOperationException(
            $"Read {typeof(T).Name} through IOptionsMonitor, as the factories under test do.");
    }

    [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)]
    private static class AiToolCallingTarget
    {
        public static void Endpoint()
        {
            // Empty: the policy resolver only needs a method that carries the attribute.
        }
    }

    // The test's service provider and the configuration it reads, which a test can change and reload.
    private sealed class TestHost(ServiceProvider services, IConfigurationRoot configuration, RecordingConfigurationSource reads)
        : IDisposable
    {
        public ServiceProvider Services => services;

        public RecordingConfigurationSource Reads => reads;

        // Changes the values, then raises the reload, as a changed configuration source does.
        public void Reload(params (string Key, string? Value)[] changes) => ConfigurationReload.Apply(configuration, changes);

        public void Dispose()
        {
            services.Dispose();
            (configuration as IDisposable)?.Dispose();
        }
    }
}
