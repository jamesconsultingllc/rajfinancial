using AwesomeAssertions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.RateLimit;
using RajFinancial.Api.Tests.Services.Storage;
using Reqnroll;

namespace RajFinancial.Api.Tests.StepDefinitions.Storage;

/// <summary>
/// Thin bindings for <c>KeylessTableStorage.feature</c> (AB#674 S1). The scenario state and the real
/// registrations live in <see cref="KeylessTableStorageContext"/>; the assertions reuse the shared
/// helpers of the Table Storage unit tests, which remain the full matrix.
/// </summary>
[Binding]
public sealed class KeylessTableStorageSteps(KeylessTableStorageContext context)
{
    private const string STORE = KeylessTableStore.NamePattern;
    // The same wording sets up (Given) and checks (Then) a connection-string store.
    private const string USES_ITS_CONNECTION_STRING = "^the " + STORE + " store uses its connection string$";
    private const string AUTHENTICATION_SETTING = "authentication";
    private const string FAIL_OPEN_POLICY = "fail-open";
    private const string ALLOWED_OUTCOME = "allowed";
    private const string ISSUED_OPERATION = "issued";

    // Not a defined mode, and carries the inert marker, so any echo of it is caught.
    private const string UNRECOGNIZED_AUTHENTICATION = "1," + SyntheticTokenCredential.InertMarker;

    [Given("^the workload-identity token file variable is not set$")]
    public void GivenTheTokenFileVariableIsNotSet() => context.SetTokenFileVariable(set: false);

    [Given("^the workload-identity token file variable is set$")]
    public void GivenTheTokenFileVariableIsSet() => context.SetTokenFileVariable(set: true);

    [Given("^both stores use connection strings$")]
    public void GivenBothStoresUseConnectionStrings()
    {
        context.UseConnectionString(KeylessTableStore.RateLimit);
        context.UseConnectionString(KeylessTableStore.ConfirmationToken);
    }

    [Given(USES_ITS_CONNECTION_STRING)]
    public void GivenTheStoreUsesItsConnectionString(string store) =>
        context.UseConnectionString(KeylessTableStore.Named(store));

    [Given("^the " + STORE + " store uses the managed identity with a valid endpoint$")]
    public void GivenTheStoreUsesTheManagedIdentity(string store)
    {
        var target = KeylessTableStore.Named(store);
        context.UseManagedIdentity(target, target.Endpoint);
    }

    [Given("^the " + STORE + " store is configured with the managed identity in Development$")]
    public void GivenTheStoreUsesTheManagedIdentityInDevelopment(string store)
    {
        GivenTheStoreUsesTheManagedIdentity(store);
        context.UseEnvironment(StubHostEnvironment.Development);
    }

    [Given("^the " + STORE + " store is configured with the managed identity and no endpoint$")]
    public void GivenTheStoreUsesTheManagedIdentityWithoutAnEndpoint(string store) =>
        context.UseManagedIdentity(KeylessTableStore.Named(store), endpoint: null);

    [Given("^the " + STORE + " store is configured with the managed identity and a SAS endpoint$")]
    public void GivenTheStoreUsesTheManagedIdentityWithASasEndpoint(string store)
    {
        var target = KeylessTableStore.Named(store);
        context.UseManagedIdentity(target, target.Endpoint + SyntheticTableEndpoints.SasMarkerQuery);
    }

    [Given("^the " + STORE + " store is configured with an endpoint on the connection-string path$")]
    public void GivenTheStoreHasAnEndpointOnTheConnectionStringPath(string store)
    {
        var target = KeylessTableStore.Named(store);
        context.UseConnectionString(target);
        context.Configure(target.AuthenticationKey, StorageAuthenticationModes.ConnectionString);
        context.Configure(target.TableServiceUriKey, target.Endpoint);
    }

    [Given("^the " + STORE + " store is configured with an unrecognized authentication value$")]
    public void GivenTheStoreHasAnUnrecognizedAuthenticationValue(string store)
    {
        var target = KeylessTableStore.Named(store);
        context.UseConnectionString(target);
        context.Configure(target.AuthenticationKey, UNRECOGNIZED_AUTHENTICATION);
    }

    [Given("^the " + STORE + " store is configured with the managed identity while the workload-identity token file is set$")]
    public void GivenTheStoreUsesTheManagedIdentityWhileTheTokenFileIsSet(string store)
    {
        GivenTheStoreUsesTheManagedIdentity(store);
        context.SetTokenFileVariable(set: true);
    }

    [Given("^the managed identity cannot issue a token$")]
    public void GivenTheManagedIdentityCannotIssueAToken() => context.IdentityCannotIssueTokens();

    [Given("^startup validation has passed$")]
    public void GivenStartupValidationHasPassed()
    {
        context.ValidateStartup();
        context.StartupFailure.Should().BeNull();
    }

    [When("^startup validation runs$")]
    public void WhenStartupValidationRuns() => context.ValidateStartup();

    [Given("^the stores have been resolved$")]
    [When("^the stores are resolved$")]
    public void WhenTheStoresAreResolved() => context.ResolveStores();

    [Given("^the stores have not yet been resolved$")]
    public void GivenTheStoresHaveNotYetBeenResolved() =>
        // The When step then builds the store for the first time, after the variable has appeared, so the store
        // must be built from the options startup validated instead of validating them again (AB#674 D2).
        context.StoresBuilt.Should().Be(0, "neither startup validation nor an earlier step may have built a store");

    [When("^a request consumes rate-limit capacity under a (fail-closed|fail-open) policy$")]
    public Task WhenARequestConsumesRateLimitCapacity(string policy) =>
        ConsumeAsync(policy == FAIL_OPEN_POLICY ? SyntheticRateLimitPolicies.FailOpen : SyntheticRateLimitPolicies.FailClosed);

    [When("^a confirmation token is (issued|claimed)$")]
    public Task WhenAConfirmationTokenIs(string operation) => RunConfirmAsync(issue: operation == ISSUED_OPERATION);

    [When("^the " + STORE + " store is used$")]
    public Task WhenTheStoreIsUsed(string store) =>
        KeylessTableStore.Named(store) == KeylessTableStore.RateLimit
            ? ConsumeAsync(SyntheticRateLimitPolicies.FailClosed)
            : RunConfirmAsync(issue: true);

    [Then("^startup succeeds$")]
    public void ThenStartupSucceeds() => context.StartupFailure.Should().BeNull();

    [Then(USES_ITS_CONNECTION_STRING)]
    public void ThenTheStoreUsesItsConnectionString(string store)
    {
        var target = KeylessTableStore.Named(store);
        context.ClientOf(target).AccountName.Should().Be(SyntheticStorageConnection.LoopbackOnlyAccount);
        TableStoreProbe.ProvisioningOf(context.StoreOf(target))
            .Should().Be(TableProvisioning.CreateIfMissing, TableStoreProbe.LegacyCreatesMissingTable);
    }

    [Then("^the " + STORE + " store uses its configured endpoint without creating its table$")]
    public void ThenTheStoreUsesItsConfiguredEndpoint(string store)
    {
        var target = KeylessTableStore.Named(store);
        var client = context.ClientOf(target);
        client.Uri.Should().Be(new Uri(target.Endpoint));
        client.AccountName.Should().Be(target.Account);
        TableStoreProbe.ProvisioningOf(context.StoreOf(target)).Should().Be(TableProvisioning.RequireExisting);
    }

    [Then("^the managed identity is never created$")]
    public void ThenTheManagedIdentityIsNeverCreated() => context.IdentitiesCreated.Should().Be(0);

    [Then("^no token is requested$")]
    public void ThenNoTokenIsRequested() => context.Identity.Calls.Should().Be(0);

    // The credential fails a request for any other scope the same sanitized way without asking the identity, so
    // this pins that the failure really came from the identity being asked for a storage token.
    [Then("^the managed identity was asked for a storage token$")]
    public void ThenTheManagedIdentityWasAskedForAStorageToken()
    {
        context.Identity.Calls.Should().BePositive();
        context.Identity.RequestedScopes.Should().OnlyContain(scope => scope == KeylessCredentialInputs.StorageScope);
    }

    [Then("^startup fails on the " + STORE + " store's (authentication|endpoint) setting$")]
    public void ThenStartupFailsOnTheSetting(string store, string setting)
    {
        var target = KeylessTableStore.Named(store);
        var key = setting == AUTHENTICATION_SETTING ? target.AuthenticationKey : target.TableServiceUriKey;
        context.StartupFailure.Should().BeOfType<OptionsValidationException>().Which.Failures
            .Should().ContainSingle().Which.Should().StartWith(key);
    }

    [Then("^the failure shows no configured value$")]
    public void ThenTheFailureShowsNoConfiguredValue()
    {
        context.StartupFailure.Should().NotBeNull();
        context.StartupFailure!.ToString()
            .Should().NotContain(SyntheticTokenCredential.InertMarker)
            .And.NotContain(SyntheticTableEndpoints.SasSignatureParameter)
            .And.NotContain(SyntheticTableEndpoints.RateLimitAccount)
            .And.NotContain(SyntheticTableEndpoints.ConfirmAccount);
    }

    [Then("^the rate-limit store reports itself unavailable$")]
    public void ThenTheRateLimitStoreReportsItselfUnavailable()
    {
        context.Decision.Should().NotBeNull();
        context.Decision!.StoreUnavailable.Should().BeTrue();
    }

    [Then("^the request is (denied|allowed)$")]
    public void ThenTheRequestIs(string outcome) =>
        context.Decision!.Allowed.Should().Be(outcome == ALLOWED_OUTCOME);

    [Then("^the " + STORE + " store looks up no connection string$")]
    public void ThenTheStoreLooksUpNoConnectionString(string store) =>
        context.AssertNoConnectionStringLookups(KeylessTableStore.Named(store));

    [Then("^only the sanitized token failure is logged$")]
    public void ThenOnlyTheSanitizedTokenFailureIsLogged() =>
        SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(context.Logs);

    [Then("^the operation fails because the confirmation-token store is unavailable$")]
    public void ThenTheOperationFailsBecauseTheStoreIsUnavailable() =>
        ConfirmStoreUnavailable.InnerFailureOf(context.OperationFailure);

    [Then("^the failure carries only the sanitized token failure$")]
    public void ThenTheFailureCarriesOnlyTheSanitizedTokenFailure() =>
        SanitizedTokenFailure.Matches(ConfirmStoreUnavailable.InnerFailureOf(context.OperationFailure))
            .Should().BeTrue("the store must wrap only the credential's sanitized failure");

    [Then("^the " + STORE + " store fails closed with the workload-identity refusal$")]
    public void ThenTheStoreFailsClosedWithTheRefusal(string store)
    {
        if (KeylessTableStore.Named(store) == KeylessTableStore.RateLimit)
        {
            // The policy is fail-closed; that the identity was never asked is checked by the next step.
            ThenTheRateLimitStoreReportsItselfUnavailable();
            context.Decision!.Allowed.Should().BeFalse();
        }
        else
        {
            WorkloadIdentityRefusal.AssertShape(ConfirmStoreUnavailable.InnerFailureOf(context.OperationFailure));
        }

        WorkloadIdentityRefusal.AssertOnlyRefusalsLogged(context.Logs);
    }

    private async Task ConsumeAsync(RateLimitPolicy policy)
    {
        var store = (IRateLimitStore)context.StoreOf(KeylessTableStore.RateLimit);
        context.Decision = await store.TryConsumeAsync(SyntheticStoreInputs.UserHash, policy, CancellationToken.None);
    }

    private async Task RunConfirmAsync(bool issue)
    {
        var store = (IConfirmationTokenStore)context.StoreOf(KeylessTableStore.ConfirmationToken);
        context.OperationFailure = await Record.ExceptionAsync(() => issue
            ? SyntheticConfirmRequests.IssueAsync(store)
            : SyntheticConfirmRequests.ClaimAsync(store));
    }
}
