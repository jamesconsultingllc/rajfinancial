using System.ClientModel.Primitives;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Collections.Generic;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Architecture.Tests.Fixtures;
using RajFinancial.Architecture.Tests.Fixtures.ConfiguredCredentials;
using RajFinancial.Architecture.Tests.Fixtures.TableStorageSelection;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// Table Storage credential invariants (AB#674).
// ----------------------------------------------------------------------------
// The keyless Table Storage path authenticates with the Function App's
// system-assigned managed identity only. Implicit or developer credential
// chains (DefaultAzureCredential and friends) could silently pick up an
// environment secret, a developer login or a different identity; secret,
// certificate, shared-key and SAS credentials reintroduce stored secrets; and a
// user-assigned identity would change which principal the planned table-scoped
// role assignments must name.
// Source: AB#674 Implementation Plan (AC5) and AGENTS.md "Security" / "Secrets".
// ============================================================================
public class TableStorageCredentialInvariantsTests
{
    private static readonly System.Reflection.Assembly ApiAssembly = typeof(IRateLimitStore).Assembly;

    private const string CREDENTIAL_SIMPLE_NAME = "TableStorageCredential";
    private const string CREDENTIAL_TYPE_NAME = "RajFinancial.Api.Services.Storage." + CREDENTIAL_SIMPLE_NAME;
    private const string RATE_LIMIT_REGISTRATION_TYPE_NAME = "RajFinancial.Api.Services.RateLimit.RateLimitServiceCollectionExtensions";
    private const string AI_REGISTRATION_TYPE_NAME = "RajFinancial.Api.Services.Ai.AiServiceCollectionExtensions";

    // The two existing legacy factories, pinned by full signature (not looked up in the assembly
    // under test), so a changed signature or a same-named overload is reported.
    private static readonly string[] LegacyClientFactorySignatures =
    [
        $"Azure.Data.Tables.TableServiceClient {RATE_LIMIT_REGISTRATION_TYPE_NAME}::CreateConnectionStringClient(" +
        "Microsoft.Extensions.Configuration.IConfiguration,RajFinancial.Api.Services.RateLimit.RateLimitOptions)",
        $"Azure.Data.Tables.TableServiceClient {AI_REGISTRATION_TYPE_NAME}::CreateConnectionStringClient(" +
        "System.IServiceProvider,RajFinancial.Shared.Contracts.Ai.AiConfirmStorageOptions)",
    ];

    // Services.Storage, Services.RateLimit and the confirm-token storage adapter, plus (by exact
    // top-level type, below) AiServiceCollectionExtensions, which builds the confirm-token
    // TableServiceClient. The rest of Services.Ai, including Services.Ai.Providers, is AI provider
    // wiring, not Table Storage, and is governed by AiProviderInvariantsTests.
    private const string TABLE_STORAGE_NAMESPACE_PATTERN =
        @"^RajFinancial\.Api\.Services\.(Storage(\..+)?|RateLimit(\..+)?|Ai\.Safety\.ConfirmTokens\.Storage(\..+)?)$";

    private static readonly string[] TableStorageTopLevelTypes = [AI_REGISTRATION_TYPE_NAME];

    private static readonly TableStorageCode TableStorageSelection = new(TABLE_STORAGE_NAMESPACE_PATTERN, TableStorageTopLevelTypes);

    // The only top-level types allowed to see the credential: itself, the keyless client factory
    // and the two DI registrations. Nested (including compiler-generated) types count as their
    // top-level type.
    private static readonly string[] AllowedCredentialConsumers =
    [
        CREDENTIAL_TYPE_NAME,
        CLIENT_FACTORY_TYPE_NAME,
        RATE_LIMIT_REGISTRATION_TYPE_NAME,
        AI_REGISTRATION_TYPE_NAME,
    ];

    private const string TABLE_SHARED_KEY_CREDENTIAL_TYPE_NAME = "Azure.Data.Tables.TableSharedKeyCredential";
    private const string AZURE_NAMED_KEY_CREDENTIAL_TYPE_NAME = "Azure.AzureNamedKeyCredential";
    private const string AZURE_SAS_CREDENTIAL_TYPE_NAME = "Azure.AzureSasCredential";

    private static readonly string[] ForbiddenCredentialTypes =
    [
        "Azure.Identity.DefaultAzureCredential",
        "Azure.Identity.ChainedTokenCredential",
        "Azure.Identity.EnvironmentCredential",
        "Azure.Identity.AzureApplicationCredential",
        "Azure.Identity.AzureCliCredential",
        "Azure.Identity.AzureDeveloperCliCredential",
        "Azure.Identity.AzurePowerShellCredential",
        "Azure.Identity.VisualStudioCredential",
        "Azure.Identity.VisualStudioCodeCredential",
        "Azure.Identity.InteractiveBrowserCredential",
        "Azure.Identity.DeviceCodeCredential",
        "Azure.Identity.SharedTokenCacheCredential",
        "Azure.Identity.UsernamePasswordCredential",
        "Azure.Identity.ClientSecretCredential",
        "Azure.Identity.ClientCertificateCredential",
        "Azure.Identity.ClientAssertionCredential",
        "Azure.Identity.OnBehalfOfCredential",
        "Azure.Identity.AuthorizationCodeCredential",
        "Azure.Identity.WorkloadIdentityCredential",
        "Azure.Identity.AzurePipelinesCredential",
        // Azure.Core 1.62's configuration-driven surface (in the Azure.Identity namespace): it builds clients
        // and credentials from configuration settings, outside the construction-site rules below.
        CONFIGURATION_EXTENSIONS_TYPE_NAME,
        "Azure.Identity.DefaultAzureCredentialOptions",
        TABLE_SHARED_KEY_CREDENTIAL_TYPE_NAME,
        AZURE_NAMED_KEY_CREDENTIAL_TYPE_NAME,
        AZURE_SAS_CREDENTIAL_TYPE_NAME,
    ];

    [Fact]
    public void TableStorageCode_ShouldNotUseImplicitOrSecretBasedCredentials()
    {
        var selected = Types.InAssembly(ApiAssembly).That().MeetCustomRule(TableStorageSelection)
            .GetTypes()
            .Select(t => t.FullName)
            .ToList();
        selected.Should().Contain(
            [
                CREDENTIAL_TYPE_NAME,
                AI_REGISTRATION_TYPE_NAME,
                RATE_LIMIT_REGISTRATION_TYPE_NAME,
                RATE_LIMIT_REGISTRATION_TYPE_NAME + REFLECTION_NESTED_TYPE_SEPARATOR + "RateLimitTableStorage",
                "RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage.TableStorageConfirmationTokenStore",
            ],
            "the rule must actually select the Table Storage client construction code, including nested types");
        selected.Should().NotContain(
            [
                "RajFinancial.Api.Services.Ai.ChatClientFactory",
                "RajFinancial.Api.Services.Ai.Providers.FoundryChatClientProvider",
            ],
            "AI provider wiring is not Table Storage code and is not constrained by these rules");

        var result = Types.InAssembly(ApiAssembly).That().MeetCustomRule(TableStorageSelection)
            .Should()
            .NotHaveDependencyOnAny(ForbiddenCredentialTypes)
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "Table Storage clients must authenticate with a connection string or the system-assigned "
            + "ManagedIdentityCredential only (AB#674 AC5). Offenders: "
            + Offenders(result));
    }

    [Fact]
    public void Only_TableStorageCredential_ShouldDependOnAzureIdentity_InTableStorageCode()
    {
        Types.InAssembly(ApiAssembly)
            .That()
            .HaveName(CREDENTIAL_SIMPLE_NAME)
            .GetTypes()
            .Select(t => t.FullName)
            .Should().Equal(
                [CREDENTIAL_TYPE_NAME],
                "the Azure.Identity exemption below is by simple name, so exactly one type may carry it");

        var result = Types.InAssembly(ApiAssembly).That().MeetCustomRule(TableStorageSelection)
            .And()
            .DoNotHaveName(CREDENTIAL_SIMPLE_NAME)
            .Should()
            .NotHaveDependencyOn("Azure.Identity")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "Azure.Identity is an allow-list of one: everything else in Table Storage code must go through "
            + "TableStorageCredential (AB#674 AC5). Offenders: "
            + Offenders(result));
    }

    [Fact]
    public void TableStorageCredential_ShouldOnlyBeUsedByTableStorageRegistrations()
    {
        var consumers = (Types
                .InAssembly(ApiAssembly)
                .Should()
                .NotHaveDependencyOn(CREDENTIAL_TYPE_NAME)
                .GetResult()
                .FailingTypeNames ?? [])
            .Select(TopLevelName)
            .Distinct()
            .ToList();

        consumers.Should().Contain(
            [
                RATE_LIMIT_REGISTRATION_TYPE_NAME,
                AI_REGISTRATION_TYPE_NAME,
            ],
            "the rule must actually see the two DI registrations");
        consumers.Should().BeSubsetOf(
            AllowedCredentialConsumers,
            "the managed-identity Table Storage credential must not be reused for other Azure clients "
            + "(AB#674: its planned role assignments are scoped to two tables only)");
    }

    // ---- IL rules over actual construction sites, across the whole API assembly ----

    private const string CLIENT_FACTORY_TYPE_NAME = "RajFinancial.Api.Services.Storage.TableStorageClientFactory";
    private const string TOKEN_EXCHANGE_GUARD_TYPE_NAME = "RajFinancial.Api.Services.Storage.TableStorageTokenExchangeGuard";

    // Pinned by full signature, like the legacy factories.
    private const string TOKEN_EXCHANGE_GUARD_READ_SIGNATURE =
        "System.Boolean " + TOKEN_EXCHANGE_GUARD_TYPE_NAME + "::IsTokenExchangeConfigured()";

    // The variable that switches Azure.Core's system-assigned identity to a workload-identity token exchange.
    private const string FEDERATED_TOKEN_FILE_VARIABLE = TableStorageRuleFixtures.TokenExchangeGuards.TokenFileVariable;
    private const string CREATE_SYSTEM_ASSIGNED_METHOD_NAME = "CreateSystemAssigned";
    private const string SYSTEM_ASSIGNED_IDENTITY_FACTORY = "CreateSystemAssignedIdentity";

    [Fact]
    public void TokenCredential_TableClients_ShouldOnlyBeBuiltByTheClientFactory()
    {
        using var module = ReadModule(ApiAssembly);
        var types = module.GetTypes().ToList();

        TokenCredentialTableClientSites(types).Should().NotBeEmpty("the rule must see the keyless client construction");
        TableClientsBuiltOutsideTheFactory(types).Should().BeEmpty(
            "keyless Table clients may only be built in TableStorageClientFactory (AB#674 AC4/AC5)");
    }

    [Fact]
    public void TokenCredential_TableClients_ShouldUseTheTableStorageCredentialResolvedFromDi()
    {
        using var module = ReadModule(ApiAssembly);
        var types = module.GetTypes().ToList();

        TokenCredentialTableClientSites(types).Should().NotBeEmpty("the rule must see the keyless client construction");
        TableClientsWithoutTheResolvedCredential(types).Should().BeEmpty(
            "the credential argument of every keyless Table client must be the TableStorageCredential resolved from DI");
    }

    [Fact]
    public void TableClients_ShouldNotBeBuiltFromSharedKeyOrSasCredentials()
    {
        using var module = ReadModule(ApiAssembly);

        KeyOrSasTableClientSites(module.GetTypes()).Should().BeEmpty(
            "Table clients must never be built from shared-key or SAS credentials, including a SAS in an endpoint-only URI");
    }

    [Fact]
    public void TableClients_ShouldNotBeRegisteredThroughTheSdkClientBuilder()
    {
        using var module = ReadModule(ApiAssembly);

        MethodsReferencing(module.GetTypes(), IsTableClientRegistration).Should().BeEmpty(
            "the SDK's AddTableServiceClient registrations build clients from a connection string (which may carry a key "
            + "or SAS), a shared key, or a credential chosen by the client builder or configuration (DefaultAzureCredential "
            + "unless overridden), and Azure.Core's AddAzureClient/AddKeyedAzureClient build them from configuration "
            + "settings, all outside the construction-site rules");
    }

    [Fact]
    public void ConnectionString_TableClients_ShouldOnlyBeBuiltByTheTwoLegacyFactories()
    {
        using var module = ReadModule(ApiAssembly);

        ConnectionStringTableClientSites(module.GetTypes()).Should().BeEquivalentTo(
            LegacyClientFactorySignatures,
            "connection-string Table clients are built only by the two existing legacy factories, so no key-based client can be added elsewhere, for example as an identity fallback");
    }

    // AB#674 AC4 (no fallback): identity mode must never read the legacy connection. The Api.Tests read
    // spies observe configuration lookups only, so direct environment-variable reads in the Table Storage
    // code are allowed only in the two legacy factories (an allowlist: neither factory is required to read
    // one) and, for AB#674 D2, in the token-exchange guard, whose one read the next rule pins. This rule
    // does not check what the legacy factories read first or when they run.
    [Fact]
    public void TableStorageCode_ShouldReadEnvironmentVariablesOnlyInTheLegacyClientFactoriesAndTheTokenExchangeGuard()
    {
        using var module = ReadModule(ApiAssembly);
        var selected = module.GetTypes().Where(TableStorageSelection.MeetsRule).ToList();

        selected.Select(t => t.FullName).Should().Contain(
            [RATE_LIMIT_REGISTRATION_TYPE_NAME, AI_REGISTRATION_TYPE_NAME, TOKEN_EXCHANGE_GUARD_TYPE_NAME],
            "the rule must actually select the Table Storage code, including both legacy factories' types and the guard");
        EnvironmentReadSites(selected)
            .Except([.. LegacyClientFactorySignatures, TOKEN_EXCHANGE_GUARD_READ_SIGNATURE], StringComparer.Ordinal)
            .Should().BeEmpty(
                "only the two legacy connection-string factories may fall back to an environment variable, "
                + "and only the token-exchange guard may read its one variable");
    }

    // AB#674 D2: the guard reads exactly the variable that turns on Azure.Core's token exchange, by its
    // literal name, through the single-argument overload (the process environment, which the SDK reads),
    // once, and reads nothing else, in itself or in any type nested in it.
    [Fact]
    public void TokenExchangeGuard_ShouldReadOnlyTheFederatedTokenFileVariable()
    {
        using var module = ReadModule(ApiAssembly);
        var guard = module.GetType(TOKEN_EXCHANGE_GUARD_TYPE_NAME);

        guard.Should().NotBeNull("the rule must select the token-exchange guard");
        GuardReadSites(guard).Should().Equal(TOKEN_EXCHANGE_GUARD_READ_SIGNATURE);
        EnvironmentVariablesRead(guard.Methods.Single(m => m.FullName == TOKEN_EXCHANGE_GUARD_READ_SIGNATURE))
            .Should().Equal(FEDERATED_TOKEN_FILE_VARIABLE);
    }

    [Fact]
    public void TableStorageCredential_ShouldOnlyBeConstructedByCreateSystemAssigned()
    {
        using var module = ReadModule(ApiAssembly);

        CredentialConstructionSites(module.GetTypes()).Should().Equal(
            [Site(CREDENTIAL_TYPE_NAME, CREATE_SYSTEM_ASSIGNED_METHOD_NAME)],
            "TableStorageCredential is only constructed by its system-assigned factory; tests use their own assembly");
    }

    [Fact]
    public void TableStorageCredential_ShouldBuildItsManagedIdentityOnlyInTheIdentityFactory()
    {
        using var module = ReadModule(ApiAssembly);

        ManagedIdentityConstructionSites(CredentialTypes(module)).Should().Equal(
            [Site(CREDENTIAL_TYPE_NAME, SYSTEM_ASSIGNED_IDENTITY_FACTORY)],
            "the wrapped managed identity is created only by the private system-assigned identity factory");
    }

    [Fact]
    public void TableStorageCredential_IdentityFactory_ShouldBuildExactlyOneIdentity()
    {
        using var module = ReadModule(ApiAssembly);

        IdentityConstructionCount(CredentialMethod(module, SYSTEM_ASSIGNED_IDENTITY_FACTORY))
            .Should().Be(1, "the identity factory builds exactly one identity");
    }

    [Fact]
    public void TableStorageCredential_ShouldBuildOnlyTheSystemAssignedIdentity()
    {
        using var module = ReadModule(ApiAssembly);
        var credentialTypes = CredentialTypes(module);

        ManagedIdentityConstructionSites(credentialTypes).Should().NotBeEmpty("the rule must see the identity construction");
        ManagedIdentityViolations(credentialTypes.SelectMany(t => t.Methods)).Should().BeEmpty(
            "the identity is built from the system-assigned argument only, never a client, object or resource ID");
    }

    [Fact]
    public void TableStorageCredential_IdentityFactory_ShouldReturnTheIdentityItBuilds()
    {
        using var module = ReadModule(ApiAssembly);

        ReturnsTheConstructedIdentity(CredentialMethod(module, SYSTEM_ASSIGNED_IDENTITY_FACTORY)).Should().BeTrue(
            "the identity factory returns exactly the system-assigned identity it builds");
    }

    [Fact]
    public void TableStorageCredential_CreateSystemAssigned_ShouldHandOverTheIdentityFactory()
    {
        using var module = ReadModule(ApiAssembly);

        HandsOverExactly(
                CredentialMethod(module, CREATE_SYSTEM_ASSIGNED_METHOD_NAME),
                CREDENTIAL_TYPE_NAME,
                CredentialMethod(module, SYSTEM_ASSIGNED_IDENTITY_FACTORY))
            .Should().BeTrue("CreateSystemAssigned hands exactly the identity factory to the deferring constructor");
    }

    [Fact]
    public void TableStorageCredential_CreateSystemAssigned_ShouldReturnTheCredentialItBuilds()
    {
        using var module = ReadModule(ApiAssembly);

        ReturnsTheWrapperItBuilds(CredentialMethod(module, CREATE_SYSTEM_ASSIGNED_METHOD_NAME), CREDENTIAL_TYPE_NAME)
            .Should().BeTrue("CreateSystemAssigned returns exactly the deferring credential it builds around the identity factory");
    }

    [Fact]
    public void TableStorageCredential_CreateSystemAssigned_ShouldTakeNoOtherMethodsAddress()
    {
        using var module = ReadModule(ApiAssembly);

        MethodPointers(CredentialMethod(module, CREATE_SYSTEM_ASSIGNED_METHOD_NAME)).Should().Equal(
            [CredentialMethod(module, SYSTEM_ASSIGNED_IDENTITY_FACTORY).FullName],
            "CreateSystemAssigned defers to the identity factory and takes no other method's address");
    }

    [Fact]
    public void TableStorageCredential_IdentityFactory_ShouldOnlyBeReferencedByCreateSystemAssigned()
    {
        using var module = ReadModule(ApiAssembly);

        FactoryReferences(module.GetTypes(), SYSTEM_ASSIGNED_IDENTITY_FACTORY).Should().Equal(
            [CredentialMethod(module, CREATE_SYSTEM_ASSIGNED_METHOD_NAME).FullName],
            "only CreateSystemAssigned, anywhere in the API, may reference the identity factory, not a same-named method elsewhere");
    }

    [Fact]
    public void TableStorageCredential_ShouldKeepTheHandedOverFactory()
    {
        using var module = ReadModule(ApiAssembly);

        StoresTheFactory(module.GetType(CREDENTIAL_TYPE_NAME)).Should().BeTrue(
            "the only constructor must run straight through and keep the handed-over factory, unmodified, in a private readonly field that nothing else in the credential or its nested types writes, and hand it to nothing but that field and its null check");
    }

    [Fact]
    public void TableStorageCredential_ShouldCreateItsIdentityOnlyInItsTokenMethods()
    {
        using var module = ReadModule(ApiAssembly);

        FactoryInvokers(CredentialTypes(module)).Should().BeEquivalentTo(
            CredentialTokenMethods(module),
            "only token requests may create the identity client, each of them its own, never construction or resolution");
    }

    [Fact]
    public void TableStorageCredential_ShouldUseEachIdentityItCreatesForOneTokenRequestOnly()
    {
        using var module = ReadModule(ApiAssembly);

        IdentityRetentionSites(CredentialTypes(module)).Should().BeEmpty(
            "the factory is only ever invoked, and the identity it creates is only the receiver of the token request made straight away, so no identity client, and no token exchange it chose, outlives that request");
    }

    [Fact]
    public void TableStorageCredentialConsumers_ShouldRequestTokensOnlyThroughItsTokenMethods()
    {
        using var module = ReadModule(ApiAssembly);

        TokenRequestCallers(module.GetTypes().Where(t => AllowedCredentialConsumers.Contains(TopLevelName(t.FullName))))
            .Should().BeEquivalentTo(
                CredentialTokenMethods(module),
                "only the credential's own token methods request a token; constructing, resolving or registering it does no identity work");
    }

    [Fact]
    public void TableStorageCredential_ShouldNeverCreateTheIdentityEagerly()
    {
        using var module = ReadModule(ApiAssembly);
        var identityFactory = CredentialMethod(module, SYSTEM_ASSIGNED_IDENTITY_FACTORY);
        var tokenMethods = CredentialTokenMethods(module);

        EagerIdentityCreation(
                CredentialTypes(module).SelectMany(t => t.Methods).Where(m => !tokenMethods.Contains(SourceMethod(m).FullName)),
                identityFactory.Name)
            .Should().BeEmpty(
                "outside its token methods the credential neither calls the identity factory nor invokes a factory delegate, so resolving it creates no identity");
    }

    [Fact]
    public void TableStorageCode_ShouldNotReferenceAUserAssignedIdentity()
    {
        using var module = ReadModule(ApiAssembly);
        var tableStorageTypes = module.GetTypes().Where(TableStorageSelection.MeetsRule).ToList();

        tableStorageTypes.Select(t => t.FullName).Should().Contain(
            [CREDENTIAL_TYPE_NAME, AI_REGISTRATION_TYPE_NAME, RATE_LIMIT_REGISTRATION_TYPE_NAME],
            "the user-assigned scan must cover the credential and both registrations");
        UserAssignedIdentityReferences(tableStorageTypes).Should().BeEmpty(
            "a user-assigned identity would need the planned table roles on another principal");
    }

    // Negative fixtures prove the IL rules above detect what they claim (they are never executed).
    [Fact]
    public void Rules_DetectATokenCredentialTableClientBuiltOutsideTheFactory()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        TableClientsBuiltOutsideTheFactory([fixtures])
            .Should().Contain(Site(fixtures.FullName, nameof(TableStorageRuleFixtures.KeylessClientOutsideTheFactory)));

        // A derived client reaches the SDK constructor through `call .ctor`, not `newobj`.
        var derived = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedKeylessClient));
        TableClientsBuiltOutsideTheFactory([derived]).Should().Equal(Site(derived.FullName, CONSTRUCTOR_NAME));
    }

    [Fact]
    public void Rules_DetectASharedKeyOrSasTableClient()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        KeyOrSasTableClientSites([NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedSharedKeyClient))])
            .Should().ContainSingle();
        KeyOrSasTableClientSites([fixtures]).Select(m => m.Name).Should().BeEquivalentTo(
            nameof(TableStorageRuleFixtures.SharedKeyClient),
            nameof(TableStorageRuleFixtures.SasInUriServiceClient),
            nameof(TableStorageRuleFixtures.SasInUriTableClient));
    }

    [Fact]
    public void Rules_DetectAConnectionStringTableClientOutsideTheLegacyFactories()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        ConnectionStringTableClientSites([fixtures]).Should().BeEquivalentTo(
            fixtures.Methods
                .Where(m => m.Name is nameof(TableStorageRuleFixtures.ConnectionStringClientOutsideTheLegacyFactories)
                    or nameof(TableStorageRuleFixtures.ConnectionStringTableClient))
                .Select(m => m.FullName));

        // Sites are reported per full signature, so a same-named factory with another signature
        // does not match a pinned legacy factory.
        var sameNamed = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.SameNamedLegacyFactories));
        var sameNamedSites = ConnectionStringTableClientSites([sameNamed]).ToList();
        sameNamedSites.Should().HaveCount(2).And.BeEquivalentTo(sameNamed.Methods.Select(m => m.FullName));
        sameNamedSites.Should().NotIntersectWith(LegacyClientFactorySignatures);
    }

    [Fact]
    public void Rules_DetectAnEnvironmentReadOutsideTheLegacyFactories()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var reads = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReadsTheEnvironment));
        var lambda = reads.NestedTypes.SelectMany(t => t.Methods).Single(m =>
            m.Name.StartsWith($"<{nameof(TableStorageRuleFixtures.ReadsTheEnvironment.InALambda)}>", StringComparison.Ordinal));

        EnvironmentReadSites(WithAllNestedTypes(reads)).Should().BeEquivalentTo(
            reads.Methods
                .Where(m => m.Name is nameof(TableStorageRuleFixtures.ReadsTheEnvironment.Variable)
                    or nameof(TableStorageRuleFixtures.ReadsTheEnvironment.ProcessVariable)
                    or nameof(TableStorageRuleFixtures.ReadsTheEnvironment.AllVariables)
                    or nameof(TableStorageRuleFixtures.ReadsTheEnvironment.AllProcessVariables)
                    or nameof(TableStorageRuleFixtures.ReadsTheEnvironment.Expanded)
                    or nameof(TableStorageRuleFixtures.ReadsTheEnvironment.AfterAnAwaitAsync))
                .Select(m => m.FullName)
                .Append(lambda.FullName),
            "every reading method and overload is reported, a lambda as itself and a read after an await as its "
            + "async method, while another Environment member is not a read");
    }

    [Fact]
    public void Rules_DetectATokenExchangeGuardThatReadsAnythingButTheTokenFileVariable()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var guards = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.TokenExchangeGuards));

        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsTheTokenFile))
            .Should().Equal(FEDERATED_TOKEN_FILE_VARIABLE);
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsAnotherVariable))
            .Should().Equal(TableStorageRuleFixtures.TokenExchangeGuards.ClientIdVariable);
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsACallersVariable))
            .Should().Equal([null], "a name that is not an immediate literal is reported as unknown");
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsTheTokenFileForTheMachine))
            .Should().Equal([null], "another overload is reported as unknown");
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsTheTokenFileAndAnother))
            .Should().Equal(FEDERATED_TOKEN_FILE_VARIABLE, TableStorageRuleFixtures.TokenExchangeGuards.TenantIdVariable);
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsAMergedVariable))
            .Should().Equal([null], "a call a branch reaches with another literal is reported as unknown");
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ReadsAllVariables))
            .Should().Equal([null], "reading all variables is reported as unknown");
        Reads(nameof(TableStorageRuleFixtures.TokenExchangeGuards.ExpandsTheTokenFile))
            .Should().Equal([null], "an expansion is reported as unknown");

        var deep = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.GuardWithADeepRead));
        var twoLevelsDown = deep.NestedTypes.Single().NestedTypes.Single().Methods.Single(m =>
            m.Name == nameof(TableStorageRuleFixtures.GuardWithADeepRead.OneLevelDown.TwoLevelsDown.ReadsTheClientId));
        GuardReadSites(deep).Should().BeEquivalentTo(
            [
                deep.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.GuardWithADeepRead.IsTokenExchangeConfigured)).FullName,
                twoLevelsDown.FullName,
            ],
            "the guard rule reports a read in a type nested two levels inside the guard, so the guard fails the rule");

        IEnumerable<string?> Reads(string name) => EnvironmentVariablesRead(guards.Methods.Single(m => m.Name == name));
    }

    [Fact]
    public void Rules_DetectAUserAssignedIdentityReferencedThroughADelegate()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        UserAssignedIdentityReferences([fixtures]).Should().Contain(
        [
            Site(fixtures.FullName, nameof(TableStorageRuleFixtures.UnusedSystemAssignedGetter)),
            Site(fixtures.FullName, nameof(TableStorageRuleFixtures.UserAssignedByDelegate)),
        ]);
    }

    [Fact]
    public void Rules_DetectASdkTableClientRegistration()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        MethodsReferencing([fixtures], IsTableClientRegistration).Should().Equal(
            Site(fixtures.FullName, nameof(TableStorageRuleFixtures.RegistersAConnectionStringClient)));

        // Azure.Core's configured registrations, emitted in memory because the surface is evaluation-only (SCME0002).
        using var surface = TableStorageInMemoryRuleFixtures.ConfigurationDrivenSurface();
        var holder = surface.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.ConfiguredSurfaceHolderName);
        holder.Methods.Select(m => m.Name).Should().Contain(TableStorageInMemoryRuleFixtures.ConfiguredNonTableClientName);
        MethodsReferencing(surface.GetTypes(), IsTableClientRegistration).Should().BeEquivalentTo(
            [
                Site(holder.FullName, TableStorageInMemoryRuleFixtures.ConfiguredTableClientName),
                Site(holder.FullName, TableStorageInMemoryRuleFixtures.KeyedConfiguredTableClientName),
                Site(holder.FullName, TableStorageInMemoryRuleFixtures.OpenConfiguredClientName),
            ],
            "every configured Table client registration (keyed, unkeyed, or of an open client type that could be a Table "
            + "client) is reported, while the configured registration of a non-Table client "
            + $"({TableStorageInMemoryRuleFixtures.ConfiguredNonTableClientName}) is not");
    }

    // The forbidden-credential rule (NetArchTest) sees the default credential chain's options. Its ban of Azure.Core's
    // configuration-driven surface has no compiled negative fixture, because that surface is evaluation-only (SCME0002).
    // The IL configuration-surface rule below covers that surface on the same selection.
    [Fact]
    public void Rules_DetectTheDefaultCredentialOptions()
    {
        const string fixtureNamespacePattern = @"^RajFinancial\.Architecture\.Tests\.Fixtures\.ConfiguredCredentials$";

        var result = Types.InAssembly(typeof(TableStorageRuleFixtures).Assembly)
            .That().MeetCustomRule(new TableStorageCode(fixtureNamespacePattern, []))
            .Should().NotHaveDependencyOnAny(ForbiddenCredentialTypes).GetResult();

        result.IsSuccessful.Should().BeFalse();
        result.FailingTypeNames.Select(AsReflectionName).Should().Equal(typeof(BuildsDefaultCredentialOptions).FullName!);
    }

    // AB#674 AC5: no Table Storage code uses Azure.Core's configuration-driven surface (any member, whatever the client
    // type, or the type itself), which builds clients and credentials from configuration settings.
    [Fact]
    public void TableStorageCode_ShouldNotReferenceTheConfigurationDrivenSurface()
    {
        using var module = ReadModule(ApiAssembly);
        var selected = module.GetTypes().Where(TableStorageSelection.MeetsRule).ToList();

        selected.Select(t => t.FullName).Should().Contain(
            [CREDENTIAL_TYPE_NAME, RATE_LIMIT_REGISTRATION_TYPE_NAME, AI_REGISTRATION_TYPE_NAME],
            "the rule must actually select the Table Storage code");
        ConfigurationSurfaceReferences(selected).Should().BeEmpty(
            "Table Storage clients and credentials are never built from configuration settings (AB#674 AC5)");
    }

    // The rule above reports each use of the surface: the configured registrations (a non-Table client's included) and
    // a credential read from configuration, through the SDK's own methods, and its type token; not the control.
    [Fact]
    public void Rules_DetectTheConfigurationDrivenSurface()
    {
        using var surface = TableStorageInMemoryRuleFixtures.ConfigurationDrivenSurface();
        var holder = surface.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.ConfiguredSurfaceHolderName);
        holder.Methods.Select(m => m.Name).Should().Contain(TableStorageInMemoryRuleFixtures.SystemAssignedControlName);

        string[] uses =
        [
            TableStorageInMemoryRuleFixtures.ConfiguredTableClientName,
            TableStorageInMemoryRuleFixtures.KeyedConfiguredTableClientName,
            TableStorageInMemoryRuleFixtures.OpenConfiguredClientName,
            TableStorageInMemoryRuleFixtures.ConfiguredNonTableClientName,
            TableStorageInMemoryRuleFixtures.ConfiguredCredentialName,
            TableStorageInMemoryRuleFixtures.SurfaceTypeTokenName,
        ];
        ConfigurationSurfaceReferences(surface.GetTypes()).Should().BeEquivalentTo(
            uses.Select(name => Site(holder.FullName, name)),
            $"every use of the surface is reported, while the control ({TableStorageInMemoryRuleFixtures.SystemAssignedControlName}) is not");
    }

    // The rules name the surface by strings. Found in the referenced Azure.Core by its shape (the one public static
    // extension class marked SCME0002), it must still be the type they name, with the methods they match among its
    // pinned public methods; a renamed, moved, added or removed overload fails here.
    [Fact]
    public void ConfigurationDrivenSurface_ShouldMatchTheReferencedSdk()
    {
        var surfaces = TableStorageInMemoryRuleFixtures.EvaluationOnlyExtensionClasses();

        surfaces.Should().ContainSingle("the rules track exactly one evaluation-only configuration surface");
        var surface = surfaces[0];
        surface.FullName.Should().Be(CONFIGURATION_EXTENSIONS_TYPE_NAME);
        ForbiddenCredentialTypes.Should().Contain(surface.FullName);
        var signatures = TableStorageInMemoryRuleFixtures.PublicStaticSignatures(surface);
        signatures.Should().BeEquivalentTo(TableStorageInMemoryRuleFixtures.PinnedConfigurationSurfaceSignatures);
        TableStorageInMemoryRuleFixtures.PublicStaticMethodNames(surface).Should().Contain(ConfiguredClientRegistrationMethods);
    }

    [Fact]
    public void Rules_SelectNestedTypesByTheirTopLevelNamespace()
    {
        const string fixtureNamespacePattern = @"^RajFinancial\.Architecture\.Tests\.Fixtures\.TableStorageSelection$";
        const string noNamespace = "(?!)";
        var fixtureAssembly = typeof(TableStorageRuleFixtures).Assembly;
        var nestedHelper = typeof(RegistrationWithNestedHelper.Helper).FullName;

        // The gap being closed: a namespace pattern does not select the nested helper.
        Types.InAssembly(fixtureAssembly).That().ResideInNamespaceMatching(fixtureNamespacePattern)
            .GetTypes().Select(t => t.FullName).Should().NotContain(nestedHelper);

        var result = Types.InAssembly(fixtureAssembly).That().MeetCustomRule(new TableStorageCode(fixtureNamespacePattern, []))
            .Should().NotHaveDependencyOnAny(ForbiddenCredentialTypes).GetResult();

        result.IsSuccessful.Should().BeFalse();
        result.FailingTypeNames.Select(AsReflectionName).Should().Equal(nestedHelper);

        // A type selected by exact top-level name (as AiServiceCollectionExtensions is) brings its
        // nested types too, while nothing else in its namespace is selected.
        var byType = new TableStorageCode(noNamespace, [typeof(RegistrationWithNestedHelper).FullName!]);
        var byTypeResult = Types.InAssembly(fixtureAssembly).That().MeetCustomRule(byType)
            .Should().NotHaveDependencyOnAny(ForbiddenCredentialTypes).GetResult();

        byTypeResult.FailingTypeNames.Select(AsReflectionName).Should().Equal(nestedHelper);
        Types.InAssembly(fixtureAssembly).That().MeetCustomRule(byType).GetTypes()
            .Should().OnlyContain(t => t.FullName!.StartsWith(typeof(RegistrationWithNestedHelper).FullName!, StringComparison.Ordinal));
    }

    [Fact]
    public void Rules_DetectATableClientThatDoesNotUseTheResolvedCredential()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        // UsesTheResolvedCredential is the compliant control: the rule must not flag it.
        string[] violations =
        [
            nameof(TableStorageRuleFixtures.KeylessClientOutsideTheFactory),
            nameof(TableStorageRuleFixtures.DiscardsTheResolvedCredential),
            nameof(TableStorageRuleFixtures.ChoosesBetweenCredentials),
            nameof(TableStorageRuleFixtures.ResolvesFromANonDiHelper),
        ];
        TableClientsWithoutTheResolvedCredential([fixtures]).Should().BeEquivalentTo(
            violations.Select(name => Site(fixtures.FullName, name)));
    }

    [Fact]
    public void Rules_DetectAManagedIdentityBuiltOutsideTheSystemAssignedFactory()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        ManagedIdentityConstructionSites([fixtures]).Should().Contain(
            Site(fixtures.FullName, nameof(TableStorageRuleFixtures.Compliant)),
            "a correctly shaped construction outside CreateSystemAssigned must still be reported");
    }

    [Fact]
    public void Rules_DetectAnIdentityCreatedEagerlyInsteadOfDeferred()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        // DefersTheIdentity is the compliant control: it only passes the factory on as a delegate.
        EagerIdentityCreation(fixtures.Methods, nameof(TableStorageRuleFixtures.Compliant)).Should().BeEquivalentTo(
            nameof(TableStorageRuleFixtures.EagerlyCreatesTheIdentity),
            nameof(TableStorageRuleFixtures.InvokesTheFactoryDelegate));
    }

    [Fact]
    public void Rules_DetectAFactoryThatIsNotTheOneHandedOver()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var wrapper = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory));
        var factory = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.Compliant));
        bool HandsOver(string method) =>
            HandsOverExactly(fixtures.Methods.Single(m => m.Name == method), wrapper.FullName, factory);

        HandsOver(nameof(TableStorageRuleFixtures.HandsOverTheFactory)).Should().BeTrue();
        HandsOver(nameof(TableStorageRuleFixtures.HandsOverAnotherFactory)).Should().BeFalse(
            "taking the factory's address is not handing it over");
        MethodPointers(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.HandsOverAnotherFactory)))
            .Should().Contain(factory.FullName, "the fixture takes the factory's address without handing it over");
        HandsOver(nameof(TableStorageRuleFixtures.HandsOverASameNamedFactory)).Should().BeFalse(
            "a method of the same name and signature on another type is not the factory");
        HandsOver(nameof(TableStorageRuleFixtures.HandsOverACachedDelegate)).Should().BeFalse(
            "a cached method-group delegate is not a straight-line hand-over, so the rule fails closed");
        // The fixture is what it claims: the impostor matches the factory in everything but its declaring type.
        var impostor = module.GetType(typeof(TableStorageRuleImpostor).FullName).Methods.Single(m => !m.IsConstructor);
        impostor.DeclaringType.FullName.Should().NotBe(factory.DeclaringType.FullName);
        impostor.FullName.Should().Be(
            factory.FullName.Replace(factory.DeclaringType.FullName, impostor.DeclaringType.FullName, StringComparison.Ordinal));
    }

    [Fact]
    public void Rules_DetectAWrapperThatDoesNotKeepTheHandedOverFactory()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        // KeepsTheFactory is the compliant control.
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory))).Should().BeTrue();
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.SubstitutesTheFactory))).Should().BeFalse();
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReassignsTheFactory))).Should().BeFalse(
            "a parameter overwritten before the load no longer holds the factory handed over");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryByReference))).Should().BeFalse(
            "a parameter whose address is taken can be overwritten through the reference");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.AlsoAcceptsACredential))).Should().BeFalse(
            "a second constructor could build the wrapper around any ready-made credential");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryLater))).Should().BeFalse(
            "a method that writes the field through a reference replaces the factory after construction");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryFromANestedType))).Should().BeFalse(
            "a type nested in the wrapper, at any depth, that writes the field through a reference replaces the factory after construction");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReturnsBeforeKeepingTheFactory))).Should().BeFalse(
            "a constructor that can return before the store leaves the factory unset");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.CopiesTheFactory))).Should().BeFalse(
            "a constructor that also copies the factory to a second field hands it out beside the store");
        StoresTheFactory(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.PassesTheFactoryOn))).Should().BeFalse(
            "a constructor that passes the factory to any method but ArgumentNullException.ThrowIfNull hands it on");
        // The early-return fixture keeps the factory exactly like the control, on its only other path.
        var returnsEarly = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReturnsBeforeKeepingTheFactory));
        returnsEarly.Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions
            .Should().Contain(i => i.OpCode.FlowControl == FlowControl.Cond_Branch, "the fixture's constructor can skip the store");
        FieldWrites(returnsEarly, returnsEarly.Fields.Single(f => f.Name == FACTORY_FIELD_NAME))
            .Should().ContainSingle("the fixture's only write to the field is the constructor store");
        // The fixtures are what they claim: each differs from the control only in the way it lets the factory be replaced.
        var replacesLater = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryLater));
        replacesLater.Fields.Single(f => f.Name == FACTORY_FIELD_NAME).IsInitOnly.Should().BeTrue(
            "the fixture's field is readonly, so only its Replace method lets the factory be replaced");
        AddressTakes(replacesLater).Should().ContainSingle("the fixture replaces the factory through the field's address")
            .Which.Method.Name.Should().Be(nameof(TableStorageRuleFixtures.ReplacesTheFactoryLater.Replace));
        var replacesNested = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryFromANestedType));
        replacesNested.Fields.Single(f => f.Name == FACTORY_FIELD_NAME).IsInitOnly.Should().BeTrue(
            "the fixture's field is readonly, so only the nested type's method lets the factory be replaced");
        AddressTakes(replacesNested).Should().ContainSingle("the fixture replaces the factory through the field's address")
            .Which.Method.DeclaringType.FullName.Should().Be(
                replacesNested.FullName + "/" + nameof(TableStorageRuleFixtures.ReplacesTheFactoryFromANestedType.Outer)
                + "/" + nameof(TableStorageRuleFixtures.ReplacesTheFactoryFromANestedType.Outer.Swapper),
                "the write sits two nesting levels below the wrapper, so it needs the rule's traversal at any depth");
        // The hand-out fixtures keep the factory exactly like the control: the store is the field's only write, and the
        // constructor loads the parameter once more, for the copy or for the hand-off.
        foreach (var handsOut in new[] { nameof(TableStorageRuleFixtures.CopiesTheFactory), nameof(TableStorageRuleFixtures.PassesTheFactoryOn) })
        {
            var fixture = NestedFixture(fixtures, handsOut);
            var ctor = fixture.Methods.Single(m => m.IsConstructor && !m.IsStatic);
            FieldWrites(fixture, fixture.Fields.Single(f => f.Name == FACTORY_FIELD_NAME))
                .Should().ContainSingle("the fixture's only write to the field is the constructor store");
            ctor.Body.Instructions.Count(i => LoadsParameter(i, ctor, 0)).Should().Be(2, "the fixture hands the factory out once");
        }
        // PassesTheFactoryOn's hand-off has the null check's shape, the parameter name and then a call with ThrowIfNull's
        // parameters and return type, so only the called method's identity tells the two apart.
        var passesOn = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.PassesTheFactoryOn));
        var passesOnCtor = passesOn.Methods.Single(m => m.IsConstructor && !m.IsStatic);
        var handOff = passesOnCtor.Body.Instructions.First(i => LoadsParameter(i, passesOnCtor, 0));
        handOff.Next.OpCode.Should().Be(OpCodes.Ldstr);
        var keep = handOff.Next.Next.Operand.Should().BeAssignableTo<MethodReference>().Which;
        var nullCheck = typeof(ArgumentNullException).GetMethod(
            nameof(ArgumentNullException.ThrowIfNull), [typeof(object), typeof(string)])!;
        keep.DeclaringType.FullName.Should().Be(passesOn.FullName);
        keep.Name.Should().Be(nameof(TableStorageRuleFixtures.PassesTheFactoryOn.Keep));
        keep.Parameters.Select(p => p.ParameterType.FullName).Should().Equal(
            nullCheck.GetParameters().Select(p => p.ParameterType.FullName));
        keep.ReturnType.FullName.Should().Be(nullCheck.ReturnType.FullName);
    }

    // The wrapper whose factory field isn't readonly is emitted in memory beside a twin whose field is readonly; the
    // two differ in nothing else, so the twin passing shows the field is what the rule rejects.
    [Fact]
    public void Rules_DetectAWrapperWhoseFactoryFieldIsNotReadonly()
    {
        using var module = TableStorageInMemoryRuleFixtures.WrappersWithAndWithoutAReadonlyFactory();
        var readonlyFactory = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.ReadonlyFactoryName);
        var writableFactory = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.WritableFactoryName);

        StoresTheFactory(readonlyFactory).Should().BeTrue("the twin keeps the factory exactly like the control");
        StoresTheFactory(writableFactory).Should().BeFalse("a factory field that isn't readonly could be replaced after construction");
        writableFactory.Fields.Single(f => f.Name == FACTORY_FIELD_NAME).IsInitOnly.Should().BeFalse(
            "the fixture's field is the one that isn't readonly");
        AddressTakes(writableFactory).Should().BeEmpty("the fixture writes its field only through the constructor store");
        FactoryInvokers([writableFactory]).Should().ContainSingle("like the control, the wrapper invokes the factory only in Inner");
    }

    // The wrapper whose readonly factory field is internal is emitted in memory beside a twin whose readonly field is
    // private; the two differ in nothing else, so the twin passing shows the field's accessibility is what the rule
    // rejects.
    [Fact]
    public void Rules_DetectAWrapperWhoseFactoryFieldIsNotPrivate()
    {
        using var module = TableStorageInMemoryRuleFixtures.WrappersWithAPrivateAndAnInternalFactory();
        var privateFactory = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.ReadonlyFactoryName);
        var internalFactory = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.InternalFactoryName);

        StoresTheFactory(privateFactory).Should().BeTrue("the twin keeps the factory exactly like the control");
        StoresTheFactory(internalFactory).Should().BeFalse("any type in the assembly could read an internal factory field and hand it out");
        var field = internalFactory.Fields.Single(f => f.Name == FACTORY_FIELD_NAME);
        field.IsAssembly.Should().BeTrue("the fixture's field is internal");
        field.IsInitOnly.Should().BeTrue("the fixture's field is readonly, so only its accessibility differs from the twin");
    }

    // Each instruction, in the fixture or in any type nested in it at any depth, that takes the address of the
    // fixture's factory field, with its method. Walks the nesting itself rather than through WithAllNestedTypes, so
    // the fixture checks don't rely on the traversal they help pin.
    private static List<(MethodDefinition Method, Instruction Instruction)> AddressTakes(TypeDefinition fixture)
    {
        var types = new List<TypeDefinition>();
        var pending = new Queue<TypeDefinition>();
        pending.Enqueue(fixture);
        while (pending.TryDequeue(out var type))
        {
            types.Add(type);
            foreach (var nested in type.NestedTypes) pending.Enqueue(nested);
        }

        return types
            .SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions.Select(i => (Method: m, Instruction: i)))
            .Where(x => x.Instruction.OpCode.Code == Code.Ldflda && x.Instruction.Operand is FieldReference { Name: FACTORY_FIELD_NAME })
            .ToList();
    }

    [Fact]
    public void Rules_DetectAHandOverThatAlsoTakesAnotherMethodsAddress()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var wrapper = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory));
        var factory = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.Compliant));
        var other = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.OtherFactory));
        var alsoTakes = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.AlsoTakesAnotherMethodsAddress));

        // HandsOverTheFactory is the control: the factory is the only address it takes.
        MethodPointers(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.HandsOverTheFactory)))
            .Should().Equal(factory.FullName);
        HandsOverExactly(alsoTakes, wrapper.FullName, factory).Should().BeTrue(
            "its hand-over is compliant, so only the address rule reports the extra method");
        MethodPointers(alsoTakes).Should().Equal(other.FullName, factory.FullName);
    }

    [Fact]
    public void Rules_DetectTheIdentityFactoryReferencedOutsideTheHandOver()
    {
        using var module = TableStorageInMemoryRuleFixtures.FactoryReferencedFromSeveralPlaces();
        var twice = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.FactoryHolderName);
        var nested = NestedFixture(twice, TableStorageInMemoryRuleFixtures.NestedHolderName);
        var create = twice.Methods.Single(m => m.Name == TableStorageInMemoryRuleFixtures.HandOverName);
        var nestedCreate = nested.Methods.Single(m => m.Name == TableStorageInMemoryRuleFixtures.HandOverName);
        var alsoHandsItOut = twice.Methods.Single(m => m.Name == TableStorageInMemoryRuleFixtures.AlsoHandsItOutName);
        var fromAnotherType = module.Types.Single(t => t.Name == TableStorageInMemoryRuleFixtures.AnotherTypeName)
            .Methods.Single(m => m.Name == TableStorageInMemoryRuleFixtures.EagerCallerName);

        nestedCreate.Name.Should().Be(create.Name, "the nested method shares the allowed method's simple name");
        FactoryReferences(module.GetTypes(), TableStorageInMemoryRuleFixtures.IdentityFactoryName)
            .Should().BeEquivalentTo(
                [create.FullName, alsoHandsItOut.FullName, nestedCreate.FullName, fromAnotherType.FullName],
                "each referencing method in the whole module is reported by its exact signature, so neither a same-named one nor a caller in another type can pass as the allowed one");
        EagerIdentityCreation([.. twice.Methods, .. nested.Methods], TableStorageInMemoryRuleFixtures.IdentityFactoryName)
            .Should().BeEmpty("all three only take the factory's address, which the eager-creation rule allows");
        EagerIdentityCreation(fromAnotherType.DeclaringType.Methods, TableStorageInMemoryRuleFixtures.IdentityFactoryName)
            .Should().Equal(TableStorageInMemoryRuleFixtures.EagerCallerName);
        IdentityConstructionCount(twice.Methods.Single(m => m.Name == TableStorageInMemoryRuleFixtures.IdentityFactoryName))
            .Should().Be(1, "the factory builds one system-assigned identity, like the production one");
    }

    [Fact]
    public void Rules_DetectAFactoryThatBuildsMoreThanOneIdentity()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        // Compliant is the control: it builds one identity.
        IdentityConstructionCount(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.Compliant)))
            .Should().Be(1);
        IdentityConstructionCount(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.BuildsTwoIdentities)))
            .Should().Be(2);
    }

    [Fact]
    public void Rules_DetectACredentialConstructedOutsideCreateSystemAssigned()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        CredentialConstructionSites([fixtures]).Should().Equal(
            Site(fixtures.FullName, nameof(TableStorageRuleFixtures.CredentialOutsideCreateSystemAssigned)));
    }

    [Fact]
    public void Rules_DetectAFactoryThatDoesNotReturnTheIdentityItBuilds()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        // Compliant is the control: it returns the identity it constructs.
        ReturnsTheConstructedIdentity(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.Compliant)))
            .Should().BeTrue();
        ReturnsTheConstructedIdentity(fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.DiscardsTheIdentity)))
            .Should().BeFalse("a discarded identity is not the credential the factory returns");
    }

    [Fact]
    public void Rules_DetectAFactoryThatDoesNotReturnTheWrapperItBuilds()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var wrapper = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory)).FullName;
        var compliant = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.Compliant));
        var handsOver = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.HandsOverTheFactory));
        var discards = fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.DiscardsTheWrapper));

        // HandsOverTheFactory is the control: it returns the wrapper it builds.
        ReturnsTheWrapperItBuilds(handsOver, wrapper).Should().BeTrue();
        HandsOverExactly(discards, wrapper, compliant).Should().BeTrue("the discarded wrapper still receives the right factory");
        ReturnsTheWrapperItBuilds(discards, wrapper).Should().BeFalse("a discarded wrapper is not the credential the factory returns");
    }

    [Fact]
    public void Rules_DetectTheFactoryInvokedOutsideTokenRequests()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var keeps = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory));
        var eager = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.InvokesTheFactoryEagerly));
        var overload = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.InvokesThroughASameNamedOverload));

        // KeepsTheFactory is the control: only its accessor invokes the factory.
        FactoryInvokers([keeps]).Should().Equal(keeps.Methods.Single(m => m.Name == "get_Inner").FullName);
        FactoryInvokers([eager]).Should().Equal(eager.Methods.Single(m => m.IsConstructor && !m.IsStatic).FullName);

        // The async override's state machine counts as the override itself; the same-named private
        // overload is reported on its own.
        var overloadReaders = FactoryInvokers(WithAllNestedTypes(overload)).ToList();
        TokenMethodOverrides(overload).Should().HaveCount(2).And.BeSubsetOf(overloadReaders);
        overloadReaders.Except(TokenMethodOverrides(overload)).Should().Equal(
            overload.Methods.Single(m => m.Name == GET_TOKEN_METHOD_NAME && !m.HasParameters).FullName);
    }

    [Fact]
    public void Rules_DetectAnIdentityThatOutlivesItsTokenRequest()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var control = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.AsksANewIdentityPerRequest));
        var keeps = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheCreatedIdentity));
        var handsOn = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.HandsTheCreatedIdentityOn));
        var handsOnWithTheRequest = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.HandsTheCreatedIdentityOnWithTheRequest));
        var handsOut = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.HandsTheFactoryOut));
        string Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name).FullName;

        // AsksANewIdentityPerRequest is the control: both overrides, the async one through its state machine, create
        // an identity and make it the receiver of the token request straight away.
        FactoryInvokers(WithAllNestedTypes(control)).Should().BeEquivalentTo(TokenMethodOverrides(control));
        IdentityRetentionSites(WithAllNestedTypes(control)).Should().BeEmpty();

        IdentityRetentionSites(WithAllNestedTypes(keeps)).Should().BeEquivalentTo(
            TokenMethodOverrides(keeps), "both overrides keep the identity they create in a field, the async one through its state machine");
        IdentityRetentionSites(WithAllNestedTypes(handsOn)).Should().Equal(
            [Method(handsOn, GET_TOKEN_METHOD_NAME)], "the identity passes through another method before its token request");
        IdentityRetentionSites(WithAllNestedTypes(handsOnWithTheRequest)).Should().Equal(
            [Method(handsOnWithTheRequest, GET_TOKEN_METHOD_NAME)],
            "the identity and the request's two arguments feed another method, not the identity's own token request");
        IdentityRetentionSites(WithAllNestedTypes(handsOut)).Should().BeEquivalentTo(
            [Method(handsOut, GET_TOKEN_METHOD_NAME), Method(handsOut, nameof(TableStorageRuleFixtures.HandsTheFactoryOut.Run))],
            "the factory is handed to another method, which returns the identity it creates instead of asking it for a token");
        // The fixtures are what they claim: each keeps the factory like the control.
        StoresTheFactory(control).Should().BeTrue();
        StoresTheFactory(keeps).Should().BeTrue();
        StoresTheFactory(handsOn).Should().BeTrue();
        StoresTheFactory(handsOnWithTheRequest).Should().BeTrue();
        StoresTheFactory(handsOut).Should().BeTrue();
    }

    [Fact]
    public void Rules_DetectATokenRequestedOutsideTheTokenMethods()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var warmUp = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.RequestsATokenWhenConstructed));
        var tokenOptions = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughTokenOptions));
        var asyncTokenOptions = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughAsyncTokenOptions));
        var forwarding = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughAForwardingHelper));
        var pointer = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughAMethodPointer));
        var asyncPointer = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughAnAsyncMethodPointer));
        var contextFree = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.WarmsUpThroughAContextFreeHelper));

        TokenRequestCallers([warmUp]).Should().Equal(warmUp.Methods.Single(m => m.IsConstructor && !m.IsStatic).FullName);
        TokenRequestCallers([fixtures]).Should().Equal(
            fixtures.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.WarmsUpTheCredential)).FullName);

        // Whatever the overload's parameters or the kind of reference, for both token methods: Azure.Core's
        // GetTokenOptions overloads, same-named helpers of another type whose context is a later parameter
        // or is built inside them (only the call site is scanned), and the token method's address taken
        // for a delegate.
        TokenRequestCallers([tokenOptions]).Should().Equal(Register(tokenOptions).FullName);
        TokenRequestCallers([asyncTokenOptions]).Should().Equal(Register(asyncTokenOptions).FullName);
        TokenRequestCallers([forwarding]).Should().Equal(Register(forwarding).FullName);
        TokenRequestCallers([pointer]).Should().Equal(Register(pointer).FullName);
        TokenRequestCallers([asyncPointer]).Should().Equal(Register(asyncPointer).FullName);
        TokenRequestCallers([contextFree]).Should().Equal(Register(contextFree).FullName);

        // The fixtures are what they claim: the options overloads, a helper whose signature carries no
        // token context, and addresses taken but never called.
        const string addressOnly = "the fixture takes the method's address and never calls it";
        ReferencesTheOptionsOverload(Register(tokenOptions), GET_TOKEN_METHOD_NAME).Should().BeTrue();
        Register(contextFree).Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Should().ContainSingle(called => called.Name == GET_TOKEN_ASYNC_METHOD_NAME)
            .Which.Parameters.Select(p => p.ParameterType.FullName).Should().Equal(
                [TOKEN_CREDENTIAL_TYPE_NAME], "the helper builds the token context itself, so only its name marks the request");
        ReferencesTheOptionsOverload(Register(asyncTokenOptions), GET_TOKEN_ASYNC_METHOD_NAME).Should().BeTrue();
        TokenMethodReferenceOpCodes(Register(pointer), GET_TOKEN_METHOD_NAME)
            .Should().Equal([OpCodes.Ldvirtftn], addressOnly);
        TokenMethodReferenceOpCodes(Register(asyncPointer), GET_TOKEN_ASYNC_METHOD_NAME)
            .Should().Equal([OpCodes.Ldvirtftn], addressOnly);

        static MethodDefinition Register(TypeDefinition fixture) =>
            fixture.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.WarmsUpThroughTokenOptions.Register));

        static bool ReferencesTheOptionsOverload(MethodDefinition method, string name) =>
            method.Body.Instructions.Any(i => i.Operand is MethodReference { Parameters: [var first, ..] } called
                && called.Name == name && first.ParameterType.FullName == typeof(GetTokenOptions).FullName);

        static IEnumerable<OpCode> TokenMethodReferenceOpCodes(MethodDefinition method, string name) =>
            method.Body.Instructions.Where(i => i.Operand is MethodReference called && called.Name == name).Select(i => i.OpCode);
    }

    [Fact]
    public void Rules_DetectAManagedIdentityBuiltThroughABaseConstructor()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var systemAssigned = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedSystemAssignedIdentity));

        // A derived identity reaches the SDK constructor through `call .ctor`, not `newobj`.
        ManagedIdentityConstructionSites([systemAssigned]).Should().Equal(Site(systemAssigned.FullName, CONSTRUCTOR_NAME));
    }

    [Fact]
    public void Rules_DetectAUserAssignedIdentityBuiltThroughABaseConstructor()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var systemAssigned = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedSystemAssignedIdentity));
        var userAssigned = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedUserAssignedIdentity));

        // The system-assigned base call is the compliant control.
        ManagedIdentityViolations(systemAssigned.Methods).Should().BeEmpty();
        ManagedIdentityViolations(userAssigned.Methods).Should().Equal(CONSTRUCTOR_NAME);
    }

    [Fact]
    public void Rules_DetectAManagedIdentityNotBuiltFromTheSystemAssignedArgument()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        ManagedIdentityViolations(fixtures.Methods).Should().BeEquivalentTo(
            nameof(TableStorageRuleFixtures.UnusedSystemAssignedGetter),
            nameof(TableStorageRuleFixtures.ChoosesBetweenIdentities));
    }

    private const string OBSOLETE_FIXTURE_MODULE_NAME = "ObsoleteClientIdFixture";
    private const string OBSOLETE_FIXTURE_TYPE_NAME = "Fixtures";
    private const string OBSOLETE_FIXTURE_METHOD_NAME = "ClientIdOverload";
    private const string OBSOLETE_FIXTURE_CLIENT_ID = "00000000-0000-0000-0000-000000000000";

    // The SDK's obsolete client-id constructor builds a user-assigned identity without naming a FromUserAssigned
    // factory. Source code here must not name an obsolete member, so the constructor is found by reflection and
    // emitted into an in-memory module (nothing is read from disk) as the instructions a compiled
    // `new ManagedIdentityCredential(clientId)` produces: the client id, null for the optional options, newobj.
    [Fact]
    public void Rules_DetectTheObsoleteClientIdConstructor()
    {
        var constructor = typeof(Azure.Identity.ManagedIdentityCredential).GetConstructor(
            [typeof(string), typeof(Azure.Identity.TokenCredentialOptions)]);
        constructor.Should().NotBeNull("the rule must be checked against the SDK's client-id constructor");

        using var module = ModuleDefinition.CreateModule(OBSOLETE_FIXTURE_MODULE_NAME, ModuleKind.Dll);
        var fixture = new TypeDefinition(
            string.Empty,
            OBSOLETE_FIXTURE_TYPE_NAME,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.ImportReference(typeof(object)));
        var method = new MethodDefinition(
            OBSOLETE_FIXTURE_METHOD_NAME,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            module.ImportReference(typeof(Azure.Identity.ManagedIdentityCredential)));
        fixture.Methods.Add(method);
        module.Types.Add(fixture);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldstr, OBSOLETE_FIXTURE_CLIENT_ID);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Newobj, module.ImportReference(constructor!));
        il.Emit(OpCodes.Ret);

        ManagedIdentityViolations(fixture.Methods).Should().Equal(OBSOLETE_FIXTURE_METHOD_NAME);
    }

    private const string SERVICE_PROVIDER_EXTENSIONS_TYPE_NAME = "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";
    private const string MANAGED_IDENTITY_ID_TYPE_NAME = "Azure.Identity.ManagedIdentityId";
    private const string MANAGED_IDENTITY_CREDENTIAL_TYPE_NAME = "Azure.Identity.ManagedIdentityCredential";
    private const string TOKEN_CREDENTIAL_TYPE_NAME = "Azure.Core.TokenCredential";
    private const string URI_TYPE_NAME = "System.Uri";
    private const string CONSTRUCTOR_NAME = ".ctor";
    private const string FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME = "System.Func`1<Azure.Core.TokenCredential>";
    private const string FACTORY_FIELD_NAME = "createInner";
    private const string NULL_CHECK_METHOD_FULL_NAME = "System.Void System.ArgumentNullException::ThrowIfNull(System.Object,System.String)";
    private const int TOKEN_REQUEST_ARGUMENT_COUNT = 2;
    private const string GET_TOKEN_METHOD_NAME = "GetToken";
    private const string GET_TOKEN_ASYNC_METHOD_NAME = "GetTokenAsync";
    private const string TOKEN_REQUEST_CONTEXT_TYPE_NAME = "Azure.Core.TokenRequestContext";
    private const string CANCELLATION_TOKEN_TYPE_NAME = "System.Threading.CancellationToken";
    private const string USER_ASSIGNED_FACTORY_PREFIX = "FromUserAssigned";
    private static readonly string TableClientRegistrationTypeName = typeof(Microsoft.Extensions.Azure.TableClientBuilderExtensions).FullName!;
    // Azure.Core's configuration-driven surface; a Table client (or an open client type that could be one) registered
    // through its registrations is a Table client registration. The surface is evaluation-only (SCME0002), so it is
    // named here by strings, never by a reference to it; ConfigurationDrivenSurface_ShouldMatchTheReferencedSdk checks
    // them against the referenced SDK.
    private const string CONFIGURATION_EXTENSIONS_TYPE_NAME = "Azure.Identity.ConfigurationExtensions";
    private const string ADD_AZURE_CLIENT_METHOD_NAME = "AddAzureClient";
    private const string ADD_KEYED_AZURE_CLIENT_METHOD_NAME = "AddKeyedAzureClient";
    private static readonly string[] ConfiguredClientRegistrationMethods = [ADD_AZURE_CLIENT_METHOD_NAME, ADD_KEYED_AZURE_CLIENT_METHOD_NAME];
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> StateMachineAttributeTypeNames =
    [
        typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute).FullName!,
        typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute).FullName!,
        typeof(System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute).FullName!,
    ];
    private const string DELEGATE_INVOKE_METHOD = "Invoke";
    private const string FUNC_TYPE_NAME_PREFIX = "System.Func`";
    private const char CECIL_NESTED_TYPE_SEPARATOR = '/';
    private const char REFLECTION_NESTED_TYPE_SEPARATOR = '+';
    private static readonly char[] NestedTypeSeparators = [CECIL_NESTED_TYPE_SEPARATOR, REFLECTION_NESTED_TYPE_SEPARATOR];
    private static readonly string[] TableClientTypeNames = ["Azure.Data.Tables.TableServiceClient", "Azure.Data.Tables.TableClient"];
    private static readonly string[] KeyOrSasCredentialTypeNames =
        [TABLE_SHARED_KEY_CREDENTIAL_TYPE_NAME, AZURE_NAMED_KEY_CREDENTIAL_TYPE_NAME, AZURE_SAS_CREDENTIAL_TYPE_NAME];

    // The coordinator-approved exception to this project's convention 6 ("No I/O", AB#674 AC4/AC5): a
    // synchronous, read-only Mono.Cecil read of the IL of an already-loaded assembly identified by typeof
    // (RajFinancial.Api or this test assembly's fixtures), from its Location, the same read NetArchTest.Rules'
    // Types.InAssembly performs. No resolver, symbols or other paths; an unreadable file fails the test, and
    // callers dispose the module.
    private static ModuleDefinition ReadModule(System.Reflection.Assembly assembly) =>
        ModuleDefinition.ReadModule(assembly.Location);

    private static string Offenders(TestResult result) => string.Join(", ", result.FailingTypeNames ?? []);

    // NetArchTest reports nested types with Cecil's separator; reflection names use '+'.
    private static string AsReflectionName(string cecilName) =>
        cecilName.Replace(CECIL_NESTED_TYPE_SEPARATOR, REFLECTION_NESTED_TYPE_SEPARATOR);

    private static IEnumerable<(MethodDefinition Method, Instruction Construction)> TableClientSites(
        IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions
                .Where(i => (i.OpCode == OpCodes.Newobj || i.OpCode == OpCodes.Call)
                            && i.Operand is MethodReference { Name: CONSTRUCTOR_NAME } ctor
                            && TableClientTypeNames.Contains(ctor.DeclaringType.FullName))
                .Select(i => (m, i)));

    private static Collection<ParameterDefinition> ConstructorParameters(Instruction construction) =>
        ((MethodReference)construction.Operand).Parameters;

    private static IEnumerable<(MethodDefinition Method, Instruction Construction)> TokenCredentialTableClientSites(
        IEnumerable<TypeDefinition> types) =>
        TableClientSites(types).Where(s =>
            ConstructorParameters(s.Construction).Any(p => p.ParameterType.FullName == TOKEN_CREDENTIAL_TYPE_NAME));

    private static IEnumerable<string> TableClientsBuiltOutsideTheFactory(IEnumerable<TypeDefinition> types) =>
        TokenCredentialTableClientSites(types)
            .Where(s => s.Method.DeclaringType.FullName != CLIENT_FACTORY_TYPE_NAME)
            .Select(s => SiteOf(s.Method));

    private static IEnumerable<string> TableClientsWithoutTheResolvedCredential(IEnumerable<TypeDefinition> types) =>
        TokenCredentialTableClientSites(types)
            .Where(s => CredentialArgument(s.Method, s.Construction) is not { OpCode.Code: Code.Call, Operand: MethodReference call }
                        || !IsResolveTableStorageCredential(call))
            .Select(s => SiteOf(s.Method));

    // The instruction that pushes the TokenCredential argument of a Table client construction,
    // found by walking back over the later arguments. Returns null (the rule then fails closed)
    // unless every later argument is a single simple load and no walked instruction can be
    // reached by a jump, so the pushed value cannot come from another path.
    private static Instruction? CredentialArgument(MethodDefinition method, Instruction construction) =>
        ArgumentPusher(
            method,
            construction,
            ConstructorParameters(construction).ToList().FindIndex(p => p.ParameterType.FullName == TOKEN_CREDENTIAL_TYPE_NAME));

    // The instruction that pushes argument `index` of a call or construction, by the same walk.
    private static Instruction? ArgumentPusher(MethodDefinition method, Instruction construction, int index)
    {
        var parameters = ConstructorParameters(construction);
        var targets = BranchTargets(method);
        if (index < 0 || targets.Contains(construction))
            return null;

        var pusher = construction.Previous;
        for (var later = parameters.Count - 1; later > index; later--)
        {
            if (pusher is null || targets.Contains(pusher) || !IsSimpleLoad(pusher))
                return null;
            pusher = pusher.Previous;
        }

        return pusher;
    }

    private static bool IsSimpleLoad(Instruction instruction) =>
        instruction.OpCode.FlowControl == FlowControl.Next
        && instruction.OpCode.StackBehaviourPop == StackBehaviour.Pop0
        && instruction.OpCode.StackBehaviourPush is StackBehaviour.Push1 or StackBehaviour.Pushi
            or StackBehaviour.Pushi8 or StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref;

    private static HashSet<Instruction> BranchTargets(MethodDefinition method)
    {
        var targets = new HashSet<Instruction>();
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is Instruction target)
                targets.Add(target);
            else if (instruction.Operand is Instruction[] switchTargets)
                targets.UnionWith(switchTargets);
        }

        foreach (var handler in method.Body.ExceptionHandlers)
            targets.UnionWith(new[] { handler.TryStart, handler.HandlerStart, handler.FilterStart }.Where(start => start is not null));

        return targets;
    }

    // Shared-key or SAS credential overloads, plus any other overload taking a Uri but no TokenCredential:
    // an endpoint-only overload's only authorization is a SAS carried in the URI itself. Every current key
    // or SAS overload also takes a Uri, so the second condition alone matches today's SDK; the first keeps
    // the rule independent of that.
    private static IEnumerable<MethodDefinition> KeyOrSasTableClientSites(IEnumerable<TypeDefinition> types) =>
        TableClientSites(types)
            .Where(s => ConstructorParameters(s.Construction) is var parameters
                        && (parameters.Any(p => KeyOrSasCredentialTypeNames.Contains(p.ParameterType.FullName))
                            || (parameters.Any(p => p.ParameterType.FullName == URI_TYPE_NAME)
                                && parameters.All(p => p.ParameterType.FullName != TOKEN_CREDENTIAL_TYPE_NAME))))
            .Select(s => s.Method);

    // Overloads with no endpoint and no credential parameter: the connection-string overloads (whose
    // key or SAS lives in the string), plus any parameterless base constructor.
    private static IEnumerable<string> ConnectionStringTableClientSites(IEnumerable<TypeDefinition> types) =>
        TableClientSites(types)
            .Where(s => ConstructorParameters(s.Construction).All(p =>
                p.ParameterType.FullName != URI_TYPE_NAME
                && p.ParameterType.FullName != TOKEN_CREDENTIAL_TYPE_NAME
                && !KeyOrSasCredentialTypeNames.Contains(p.ParameterType.FullName)))
            .Select(s => SourceMethod(s.Method).FullName)
            .Distinct();

    // Microsoft DI's ServiceProviderServiceExtensions.GetRequiredService<TableStorageCredential>(IServiceProvider),
    // matched by declaring type and signature so a same-named helper cannot stand in for it.
    private static bool IsResolveTableStorageCredential(MethodReference call) =>
        call is GenericInstanceMethod { Name: "GetRequiredService" } generic
        && generic.DeclaringType.FullName == SERVICE_PROVIDER_EXTENSIONS_TYPE_NAME
        && generic.ElementMethod.Parameters is [{ ParameterType.FullName: "System.IServiceProvider" }]
        && generic.GenericArguments is [{ FullName: CREDENTIAL_TYPE_NAME }];

    // The credential type plus its compiler-generated nested types (lambdas, async state machines).
    private static List<TypeDefinition> CredentialTypes(ModuleDefinition module) =>
        module.GetTypes().Where(t => TopLevelName(t.FullName) == CREDENTIAL_TYPE_NAME).ToList();

    private static MethodDefinition CredentialMethod(ModuleDefinition module, string name) =>
        module.GetType(CREDENTIAL_TYPE_NAME).Methods.Single(m => m.Name == name);

    private static List<string> CredentialTokenMethods(ModuleDefinition module)
    {
        var tokenMethods = TokenMethodOverrides(module.GetType(CREDENTIAL_TYPE_NAME)).ToList();
        tokenMethods.Should().HaveCount(2, "the credential overrides GetToken and GetTokenAsync");
        return tokenMethods;
    }

    // Both rules share ConstructionSites, so the derived-identity fixture also proves the base-constructor form
    // for the credential, which is sealed and so cannot have a derived fixture of its own.
    private static IEnumerable<string> CredentialConstructionSites(IEnumerable<TypeDefinition> types) =>
        ConstructionSites(types, CREDENTIAL_TYPE_NAME);

    private static IEnumerable<string> ManagedIdentityConstructionSites(IEnumerable<TypeDefinition> types) =>
        ConstructionSites(types, MANAGED_IDENTITY_CREDENTIAL_TYPE_NAME);

    private static IEnumerable<string> ConstructionSites(IEnumerable<TypeDefinition> types, string typeName) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i => IsConstructionOf(i, typeName)))
            .Select(SiteOf);

    private static string SiteOf(MethodDefinition method) => Site(method.DeclaringType.FullName, method.Name);

    // A method as Cecil's full names write it: Type::Method.
    private static string Site(string typeName, string methodName) => $"{typeName}::{methodName}";

    private static bool IsManagedIdentityConstruction(Instruction instruction) =>
        IsConstructionOf(instruction, MANAGED_IDENTITY_CREDENTIAL_TYPE_NAME);

    // A construction is either newobj or a derived type's base-constructor call.
    private static bool IsConstructionOf(Instruction instruction, string typeName) =>
        (instruction.OpCode == OpCodes.Newobj
         || (instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference { Name: CONSTRUCTOR_NAME }))
        && instruction.Operand is MethodReference ctor
        && ctor.DeclaringType.FullName == typeName;

    // Methods that construct a ManagedIdentityCredential other than as
    // new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned), with the getter as the
    // constructor's immediate argument and no jump that could reach the constructor with another value.
    private static IEnumerable<string> ManagedIdentityViolations(IEnumerable<MethodDefinition> methods) =>
        methods.Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                IsManagedIdentityConstruction(i)
                && (!IsSystemAssignedConstruction(i) || BranchTargets(m).Contains(i))))
            .Select(m => m.Name);

    private static bool IsSystemAssignedConstruction(Instruction construction) =>
        construction.Operand is MethodReference { Parameters: [var parameter] }
        && parameter.ParameterType.FullName == MANAGED_IDENTITY_ID_TYPE_NAME
        && construction.Previous is { OpCode.Code: Code.Call, Operand: MethodReference getter }
        && getter.DeclaringType.FullName == MANAGED_IDENTITY_ID_TYPE_NAME
        && getter.Name == "get_SystemAssigned";

    // The factories a method hands to the deferring wrapper's Func<TokenCredential> constructor: the
    // target method of a delegate created from a null target and a method pointer immediately before
    // that constructor, with no instruction reachable by a jump. Null (the rule then fails closed) for
    // any other shape, including a cached method-group delegate.
    private static IEnumerable<MethodReference?> DeferredFactories(MethodDefinition method, string wrapperTypeName)
    {
        var targets = BranchTargets(method);
        foreach (var construction in method.Body.Instructions.Where(i =>
                     i.OpCode == OpCodes.Newobj
                     && i.Operand is MethodReference { Parameters: [{ ParameterType.FullName: FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME }] } ctor
                     && ctor.DeclaringType.FullName == wrapperTypeName))
        {
            var createDelegate = construction.Previous;
            var pointer = createDelegate?.Previous;
            var target = pointer?.Previous;
            yield return createDelegate is { OpCode.Code: Code.Newobj, Operand: MethodReference { DeclaringType.FullName: FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME } }
                         && pointer is { OpCode.Code: Code.Ldftn, Operand: MethodReference factory }
                         && target is { OpCode.Code: Code.Ldnull }
                         && !targets.Contains(construction) && !targets.Contains(createDelegate) && !targets.Contains(pointer)
                ? factory
                : null;
        }
    }

    // Whether the method hands exactly this factory (matched by full signature, so a same-named
    // method elsewhere does not count) to the wrapper, in its only construction of the wrapper.
    private static bool HandsOverExactly(MethodDefinition method, string wrapperTypeName, MethodDefinition factory) =>
        DeferredFactories(method, wrapperTypeName).ToList() is [{ } handedOver] && handedOver.FullName == factory.FullName;

    // Whether the method's only return directly returns its construction of the wrapper through the
    // Func<TokenCredential> constructor, with no jump to that return.
    private static bool ReturnsTheWrapperItBuilds(MethodDefinition method, string wrapperTypeName) =>
        method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList() is [{ Previous: { } construction } ret]
        && construction is
        {
            OpCode.Code: Code.Newobj,
            Operand: MethodReference { Parameters: [{ ParameterType.FullName: FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME }] } ctor,
        }
        && ctor.DeclaringType.FullName == wrapperTypeName
        && !BranchTargets(method).Contains(ret);

    // Whether the wrapper's only instance constructor takes a Func<TokenCredential> and stores that
    // parameter, unmodified, in its private readonly instance Func<TokenCredential> factory field without chaining
    // to another wrapper constructor, and whether that store is the only write the field ever gets: no
    // other instruction in the wrapper or in any type nested in it, the constructor included, stores to it
    // or takes its address. "Unmodified": the constructor never writes the parameter or takes its address,
    // and the store's value is that parameter's load. The constructor loads the parameter only for that store
    // and as the argument of ArgumentNullException.ThrowIfNull(object, string), so it hands the factory to
    // nothing else, such as a second field or another method. The constructor runs straight through, so it
    // cannot return without the store.
    private static bool StoresTheFactory(TypeDefinition wrapper)
    {
        if (wrapper.Methods.Where(m => m.IsConstructor && !m.IsStatic).ToList()
            is not [{ Parameters: [{ ParameterType.FullName: FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME }] } ctor])
            return false;

        if (wrapper.Fields.Where(f => f.Name == FACTORY_FIELD_NAME).ToList()
            is not [{ IsStatic: false, IsPrivate: true, IsInitOnly: true, FieldType.FullName: FUNC_OF_TOKEN_CREDENTIAL_TYPE_NAME } factoryField])
            return false;

        var instructions = ctor.Body.Instructions;
        var stores = instructions
            .Where(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: FACTORY_FIELD_NAME }).ToList();
        var chains = instructions.Any(i => i.OpCode == OpCodes.Call
            && i.Operand is MethodReference { Name: CONSTRUCTOR_NAME } called && called.DeclaringType.FullName == wrapper.FullName);
        return !chains
               && RunsStraightThrough(ctor)
               && !WritesOrAddressesParameter(ctor, 0)
               && stores is [{ Previous: { } factory } store]
               && FieldWrites(wrapper, factoryField).ToList() is [var onlyWrite] && onlyWrite == store
               && !BranchTargets(ctor).Contains(store)
               && LoadsParameter(factory, ctor, 0)
               && instructions.Where(i => LoadsParameter(i, ctor, 0)).All(load => load == factory || IsNullCheckArgument(load));
    }

    // Whether the parameter load is the argument of ArgumentNullException.ThrowIfNull(object, string), called
    // straight after the parameter name the compiler passes for it. Matched by the method's full name.
    private static bool IsNullCheckArgument(Instruction load) =>
        load.Next is { OpCode.Code: Code.Ldstr, Next: { OpCode.Code: Code.Call, Operand: MethodReference check } }
        && check.FullName == NULL_CHECK_METHOD_FULL_NAME;

    // Every instruction, in the type or in any type nested in it at any depth, that stores to the instance
    // field or takes its address (stfld or ldflda; the static-field opcodes can't legally name an instance
    // field). Matched by the field's name, declaring type and field type, without resolving any reference.
    private static IEnumerable<Instruction> FieldWrites(TypeDefinition type, FieldDefinition field) =>
        WithAllNestedTypes(type)
            .SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions)
            .Where(i => i.OpCode.Code is Code.Stfld or Code.Ldflda
                        && i.Operand is FieldReference written
                        && written.Name == field.Name
                        && written.DeclaringType.FullName == field.DeclaringType.FullName
                        && written.FieldType.FullName == field.FieldType.FullName);

    private static IEnumerable<TypeDefinition> WithAllNestedTypes(TypeDefinition type) =>
        [type, .. type.NestedTypes.SelectMany(WithAllNestedTypes)];

    // Whether every instruction runs on the method's only normal path: no branch, conditional branch,
    // switch or leave, no exception handler, and its only return is its last instruction.
    private static bool RunsStraightThrough(MethodDefinition method) =>
        !method.Body.HasExceptionHandlers
        && method.Body.Instructions.All(i => i.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch))
        && method.Body.Instructions.Where(i => i.OpCode.Code == Code.Ret).ToList() is [var onlyReturn]
        && onlyReturn == method.Body.Instructions[^1];

    private static bool WritesOrAddressesParameter(MethodDefinition method, int index) =>
        method.Body.Instructions.Any(i =>
            i.OpCode.Code is Code.Starg or Code.Starg_S or Code.Ldarga or Code.Ldarga_S
            && i.Operand is ParameterDefinition { Index: var written }
            && written == index);

    private static bool LoadsParameter(Instruction instruction, MethodDefinition method, int index) =>
        instruction.OpCode.Code switch
        {
            Code.Ldarg_0 => index + (method.HasThis ? 1 : 0) == 0,
            Code.Ldarg_1 => index + (method.HasThis ? 1 : 0) == 1,
            Code.Ldarg_2 => index + (method.HasThis ? 1 : 0) == 2,
            Code.Ldarg_3 => index + (method.HasThis ? 1 : 0) == 3,
            Code.Ldarg_S or Code.Ldarg => instruction.Operand is ParameterDefinition { Index: var i } && i == index,
            _ => false,
        };

    private static TypeDefinition NestedFixture(TypeDefinition fixtures, string name) =>
        fixtures.NestedTypes.Single(t => t.Name == name);

    // Whether the method's only return directly returns its managed-identity construction, with no
    // jump to that return.
    private static bool ReturnsTheConstructedIdentity(MethodDefinition method) =>
        method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList() is [{ Previous: { } construction } ret]
        && IsManagedIdentityConstruction(construction)
        && !BranchTargets(method).Contains(ret);

    // The source methods (exact signatures) that invoke a factory delegate (any Func<...>.Invoke).
    private static IEnumerable<string> FactoryInvokers(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(IsFactoryInvocation))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    // The source methods (exact signatures) in which the factory or an identity it creates could outlive one token
    // request: a load of the factory field that is not invoked straight away (the factory handed out or kept), or a
    // factory invocation whose result is anything but the receiver of a token request made straight away (the identity
    // kept, cached or handed out). An identity created and asked for a token in one go is gone after that request.
    private static IEnumerable<string> IdentityRetentionSites(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                (i.OpCode.Code == Code.Ldfld && i.Operand is FieldReference { Name: FACTORY_FIELD_NAME } && !IsFactoryInvocation(i.Next))
                || (IsFactoryInvocation(i) && !IsReceiverOfATokenRequest(m, i))))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    private static bool IsFactoryInvocation(Instruction? instruction) =>
        instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference { Name: DELEGATE_INVOKE_METHOD } target }
        && target.DeclaringType.FullName.StartsWith(FUNC_TYPE_NAME_PREFIX, StringComparison.Ordinal);

    // Whether the invocation's result is the receiver of a TokenCredential GetToken or GetTokenAsync call on the same
    // path straight after it, with only that call's two arguments loaded in between (each a simple load, or a simple
    // load and a field load from it, as an async state machine loads its hoisted parameters) and no jump into them.
    private static bool IsReceiverOfATokenRequest(MethodDefinition method, Instruction invocation)
    {
        var targets = BranchTargets(method);
        var arguments = 0;
        for (var next = invocation.Next; next is not null && !targets.Contains(next); next = next.Next)
        {
            if (IsSimpleLoad(next))
                arguments++;
            else if (next.OpCode.Code != Code.Ldfld || next.Previous == invocation || !IsSimpleLoad(next.Previous))
                return arguments == TOKEN_REQUEST_ARGUMENT_COUNT && IsTokenRequest(next);
        }

        return false;
    }

    private static bool IsTokenRequest(Instruction instruction) =>
        instruction is
        {
            OpCode.Code: Code.Call or Code.Callvirt,
            Operand: MethodReference
            {
                Name: GET_TOKEN_METHOD_NAME or GET_TOKEN_ASYNC_METHOD_NAME,
                DeclaringType.FullName: TOKEN_CREDENTIAL_TYPE_NAME,
            } target,
        }
        && target.Parameters.Select(p => p.ParameterType.FullName)
            .SequenceEqual([TOKEN_REQUEST_CONTEXT_TYPE_NAME, CANCELLATION_TOKEN_TYPE_NAME]);

    // The source methods (exact signatures) that request a token: any reference (a call or a method
    // pointer) to a method named GetToken or GetTokenAsync, whatever its declaring type or parameters.
    // That covers the TokenRequestContext overloads, Azure.Core's GetTokenOptions overloads (inherited
    // from System.ClientModel's AuthenticationTokenProvider) and same-named helpers, whether their
    // context is a later parameter or is built inside them.
    private static IEnumerable<string> TokenRequestCallers(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference { Name: GET_TOKEN_METHOD_NAME or GET_TOKEN_ASYNC_METHOD_NAME }))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    // The exact signatures of the type's overrides of TokenCredential.GetToken and GetTokenAsync. A
    // same-named overload is not an override, and an override's signature cannot be reused.
    private static IEnumerable<string> TokenMethodOverrides(TypeDefinition type) =>
        type.Methods
            .Where(m => m is { IsVirtual: true, IsNewSlot: false, Name: GET_TOKEN_METHOD_NAME or GET_TOKEN_ASYNC_METHOD_NAME }
                && m.Parameters.Select(p => p.ParameterType.FullName)
                    .SequenceEqual([TOKEN_REQUEST_CONTEXT_TYPE_NAME, CANCELLATION_TOKEN_TYPE_NAME]))
            .Select(m => m.FullName);

    // A compiler-generated async or iterator state machine counts as the method whose
    // state-machine attribute names it; anything else (including lambdas and local functions)
    // counts as itself, so it never matches an allowed method.
    private static MethodDefinition SourceMethod(MethodDefinition method) =>
        method.DeclaringType is { IsNested: true, DeclaringType: { } owner } stateMachine
        && owner.Methods.FirstOrDefault(m => m.CustomAttributes.Any(a =>
            StateMachineAttributeTypeNames.Contains(a.AttributeType.FullName)
            && a.ConstructorArguments is [{ Value: TypeReference target }]
            && target.FullName == stateMachine.FullName)) is { } kickoff
            ? kickoff
            : method;

    // The guard rule's selection: the environment reads in the guard and in every type nested in it, at any depth.
    private static IEnumerable<string> GuardReadSites(TypeDefinition guard) => EnvironmentReadSites(WithAllNestedTypes(guard));

    // How many managed identities the method constructs.
    private static int IdentityConstructionCount(MethodDefinition method) =>
        method.Body.Instructions.Count(IsManagedIdentityConstruction);

    // The exact signatures of the methods whose address the method takes (ldftn or ldvirtftn), in order.
    private static IEnumerable<string> MethodPointers(MethodDefinition method) =>
        method.Body.Instructions
            .Where(i => i.OpCode == OpCodes.Ldftn || i.OpCode == OpCodes.Ldvirtftn)
            .Select(i => ((MethodReference)i.Operand).FullName);

    // The source methods (exact signatures) that reference a method of this name in any way: a call or
    // a method pointer. The target matches by name alone, so any same-named method counts as the factory.
    // Each referencing method is reported by its exact signature, so a same-named method elsewhere never
    // passes as the allowed one.
    private static IEnumerable<string> FactoryReferences(IEnumerable<TypeDefinition> types, string factoryName) =>
        MethodsWithAReference(types, target => target.Name == factoryName).Select(m => SourceMethod(m).FullName).Distinct();

    // Methods that create the identity eagerly: calling the factory directly (anything but taking its
    // address for a delegate) or invoking a factory delegate themselves.
    private static IEnumerable<string> EagerIdentityCreation(IEnumerable<MethodDefinition> methods, string factoryName) =>
        methods.Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference target
                && ((target.Name == factoryName && i.OpCode != OpCodes.Ldftn)
                    || (target.Name == DELEGATE_INVOKE_METHOD
                        && target.DeclaringType.FullName.StartsWith(FUNC_TYPE_NAME_PREFIX, StringComparison.Ordinal)))))
            .Select(m => m.Name);

    private static string TopLevelName(string typeName) =>
        typeName.Split(NestedTypeSeparators)[0];

    // Methods that reference a ManagedIdentityId.FromUserAssigned* factory in any way: a call, or a
    // method pointer (ldftn) behind a delegate whose Invoke would call it.
    private static IEnumerable<string> UserAssignedIdentityReferences(IEnumerable<TypeDefinition> types) =>
        MethodsReferencing(types, target =>
            target.DeclaringType.FullName == MANAGED_IDENTITY_ID_TYPE_NAME
            && target.Name.StartsWith(USER_ASSIGNED_FACTORY_PREFIX, StringComparison.Ordinal));

    private static bool IsTableClientRegistration(MethodReference target) =>
        target.DeclaringType.FullName == TableClientRegistrationTypeName
        || (target.DeclaringType.FullName == CONFIGURATION_EXTENSIONS_TYPE_NAME
            && ConfiguredClientRegistrationMethods.Contains(target.Name)
            && target is GenericInstanceMethod { GenericArguments: [var client, ..] }
            && (client.IsGenericParameter || TableClientTypeNames.Contains(client.FullName)));

    // The methods with any instruction that names Azure.Core's configuration-driven surface: a call of, or a method
    // pointer to, any of its members (whatever the client type), or its type token.
    private static IEnumerable<string> ConfigurationSurfaceReferences(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i => NamesTheConfigurationSurface(i.Operand)))
            .Select(SiteOf)
            .Distinct();

    private static bool NamesTheConfigurationSurface(object? operand) => operand switch
    {
        TypeReference type => type.FullName == CONFIGURATION_EXTENSIONS_TYPE_NAME,
        MemberReference member => member.DeclaringType?.FullName == CONFIGURATION_EXTENSIONS_TYPE_NAME,
        _ => false,
    };

    // The methods (Type::Method) with any instruction (call, newobj or method pointer) whose operand matches.
    private static IEnumerable<string> MethodsReferencing(IEnumerable<TypeDefinition> types, Func<MethodReference, bool> matches) =>
        MethodsWithAReference(types, matches).Select(SiteOf).Distinct();

    private static IEnumerable<MethodDefinition> MethodsWithAReference(
        IEnumerable<TypeDefinition> types, Func<MethodReference, bool> matches) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference target && matches(target)));

    private static readonly string EnvironmentTypeName = typeof(Environment).FullName!;

    private static readonly string[] EnvironmentVariableReaders =
    [
        nameof(Environment.GetEnvironmentVariable),
        nameof(Environment.GetEnvironmentVariables),
        nameof(Environment.ExpandEnvironmentVariables),
    ];

    // The source methods (exact signatures) that read environment variables directly through
    // System.Environment, any overload; other Environment members read no variable.
    private static IEnumerable<string> EnvironmentReadSites(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference target && IsEnvironmentRead(target)))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    private static bool IsEnvironmentRead(MethodReference target) =>
        target.DeclaringType.FullName == EnvironmentTypeName && EnvironmentVariableReaders.Contains(target.Name);

    // Each environment read in the method, in order: the variable name when the read is a direct call of the
    // single-argument GetEnvironmentVariable overload with an immediate literal name on the only path into the
    // call; null for any other read (another overload, all variables, an expansion, a delegate, a name that is
    // not an immediate literal, or a call a branch can reach with a different argument).
    private static List<string?> EnvironmentVariablesRead(MethodDefinition method)
    {
        var targets = BranchTargets(method);
        return method.Body.Instructions
            .Where(i => i.Operand is MethodReference target && IsEnvironmentRead(target))
            .Select(i => i.OpCode.Code == Code.Call
                && i.Operand is MethodReference { Name: nameof(Environment.GetEnvironmentVariable), Parameters.Count: 1 }
                && !targets.Contains(i)
                && i.Previous is { OpCode.Code: Code.Ldstr, Operand: string name }
                    ? name
                    : null)
            .ToList();
    }

    // NetArchTest reports a nested type's namespace as its declaring type's full name, so a
    // namespace pattern silently skips nested (including compiler-generated) types; select every
    // type by its top-level type instead: by that type's namespace, or by its exact full name.
    private sealed class TableStorageCode(string namespacePattern, IReadOnlyCollection<string> topLevelTypeNames) : ICustomRule
    {
        public bool MeetsRule(TypeDefinition type)
        {
            var topLevel = type;
            while (topLevel.DeclaringType is { } declaring)
                topLevel = declaring;
            return topLevelTypeNames.Contains(topLevel.FullName)
                || Regex.IsMatch(topLevel.Namespace, namespacePattern, RegexOptions.None, RegexTimeout);
        }
    }
}
