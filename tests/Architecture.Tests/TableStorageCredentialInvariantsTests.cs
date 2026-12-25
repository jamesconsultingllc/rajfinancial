using System.ClientModel.Primitives;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Collections.Generic;
using NetArchTest.Rules;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Architecture.Tests.Fixtures;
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

    private const string CredentialSimpleName = "TableStorageCredential";
    private const string CredentialTypeName = "RajFinancial.Api.Services.Storage." + CredentialSimpleName;
    private const string RateLimitRegistrationTypeName = "RajFinancial.Api.Services.RateLimit.RateLimitServiceCollectionExtensions";
    private const string AiRegistrationTypeName = "RajFinancial.Api.Services.Ai.AiServiceCollectionExtensions";

    // The two existing legacy factories, pinned by full signature (not looked up in the assembly
    // under test), so a changed signature or a same-named overload is reported.
    private static readonly string[] LegacyClientFactorySignatures =
    [
        $"Azure.Data.Tables.TableServiceClient {RateLimitRegistrationTypeName}::CreateConnectionStringClient(" +
        "Microsoft.Extensions.Configuration.IConfiguration,RajFinancial.Api.Services.RateLimit.RateLimitOptions)",
        $"Azure.Data.Tables.TableServiceClient {AiRegistrationTypeName}::CreateConnectionStringClient(" +
        "System.IServiceProvider,RajFinancial.Shared.Contracts.Ai.AiConfirmStorageOptions)",
    ];

    // Services.Storage, Services.RateLimit and the confirm-token storage adapter, plus (by exact
    // top-level type, below) AiServiceCollectionExtensions, which builds the confirm-token
    // TableServiceClient. The rest of Services.Ai, including Services.Ai.Providers, is AI provider
    // wiring, not Table Storage, and is governed by AiProviderInvariantsTests.
    private const string TableStorageNamespacePattern =
        @"^RajFinancial\.Api\.Services\.(Storage(\..+)?|RateLimit(\..+)?|Ai\.Safety\.ConfirmTokens\.Storage(\..+)?)$";

    private static readonly string[] TableStorageTopLevelTypes = [AiRegistrationTypeName];

    private static readonly TableStorageCode TableStorageSelection = new(TableStorageNamespacePattern, TableStorageTopLevelTypes);

    // The only top-level types allowed to see the credential: itself, the keyless client factory
    // and the two DI registrations. Nested (including compiler-generated) types count as their
    // top-level type.
    private static readonly string[] AllowedCredentialConsumers =
    [
        CredentialTypeName,
        ClientFactoryTypeName,
        RateLimitRegistrationTypeName,
        AiRegistrationTypeName,
    ];

    private const string TableSharedKeyCredentialTypeName = "Azure.Data.Tables.TableSharedKeyCredential";
    private const string AzureNamedKeyCredentialTypeName = "Azure.AzureNamedKeyCredential";
    private const string AzureSasCredentialTypeName = "Azure.AzureSasCredential";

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
        TableSharedKeyCredentialTypeName,
        AzureNamedKeyCredentialTypeName,
        AzureSasCredentialTypeName,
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
                CredentialTypeName,
                AiRegistrationTypeName,
                RateLimitRegistrationTypeName,
                RateLimitRegistrationTypeName + ReflectionNestedTypeSeparator + "RateLimitTableStorage",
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
            .HaveName(CredentialSimpleName)
            .GetTypes()
            .Select(t => t.FullName)
            .Should().Equal(
                [CredentialTypeName],
                "the Azure.Identity exemption below is by simple name, so exactly one type may carry it");

        var result = Types.InAssembly(ApiAssembly).That().MeetCustomRule(TableStorageSelection)
            .And()
            .DoNotHaveName(CredentialSimpleName)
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
                .NotHaveDependencyOn(CredentialTypeName)
                .GetResult()
                .FailingTypeNames ?? [])
            .Select(TopLevelName)
            .Distinct()
            .ToList();

        consumers.Should().Contain(
            [
                RateLimitRegistrationTypeName,
                AiRegistrationTypeName,
            ],
            "the rule must actually see the two DI registrations");
        consumers.Should().BeSubsetOf(
            AllowedCredentialConsumers,
            "the managed-identity Table Storage credential must not be reused for other Azure clients "
            + "(AB#674: its planned role assignments are scoped to two tables only)");
    }

    // ---- IL rules over actual construction sites, across the whole API assembly ----

    private const string ClientFactoryTypeName = "RajFinancial.Api.Services.Storage.TableStorageClientFactory";
    private const string CreateSystemAssignedMethodName = "CreateSystemAssigned";
    private const string SystemAssignedIdentityFactory = "CreateSystemAssignedIdentity";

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
            + "unless overridden), outside the construction-site rules");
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
    // one). This rule does not check what those factories read first or when they run.
    [Fact]
    public void TableStorageCode_ShouldReadEnvironmentVariablesOnlyInTheLegacyClientFactories()
    {
        using var module = ReadModule(ApiAssembly);

        EnvironmentReadSites(module.GetTypes().Where(TableStorageSelection.MeetsRule))
            .Except(LegacyClientFactorySignatures, StringComparer.Ordinal)
            .Should().BeEmpty("only the two legacy connection-string factories may fall back to an environment variable");
    }

    [Fact]
    public void TableStorageCredential_ShouldOnlyBeConstructedByCreateSystemAssigned()
    {
        using var module = ReadModule(ApiAssembly);

        CredentialConstructionSites(module.GetTypes()).Should().Equal(
            [Site(CredentialTypeName, CreateSystemAssignedMethodName)],
            "TableStorageCredential is only constructed by its system-assigned factory; tests use their own assembly");
    }

    [Fact]
    public void TableStorageCredential_ShouldBuildItsManagedIdentityOnlyInTheIdentityFactory()
    {
        using var module = ReadModule(ApiAssembly);

        ManagedIdentityConstructionSites(CredentialTypes(module)).Should().Equal(
            [Site(CredentialTypeName, SystemAssignedIdentityFactory)],
            "the wrapped managed identity is created only by the private system-assigned identity factory");
    }

    [Fact]
    public void TableStorageCredential_IdentityFactory_ShouldBuildExactlyOneIdentity()
    {
        using var module = ReadModule(ApiAssembly);

        IdentityConstructionCount(CredentialMethod(module, SystemAssignedIdentityFactory))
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

        ReturnsTheConstructedIdentity(CredentialMethod(module, SystemAssignedIdentityFactory)).Should().BeTrue(
            "the identity factory returns exactly the system-assigned identity it builds");
    }

    [Fact]
    public void TableStorageCredential_CreateSystemAssigned_ShouldHandOverTheIdentityFactory()
    {
        using var module = ReadModule(ApiAssembly);

        HandsOverExactly(
                CredentialMethod(module, CreateSystemAssignedMethodName),
                CredentialTypeName,
                CredentialMethod(module, SystemAssignedIdentityFactory))
            .Should().BeTrue("CreateSystemAssigned hands exactly the identity factory to the deferring constructor");
    }

    [Fact]
    public void TableStorageCredential_CreateSystemAssigned_ShouldTakeNoOtherMethodsAddress()
    {
        using var module = ReadModule(ApiAssembly);

        MethodPointers(CredentialMethod(module, CreateSystemAssignedMethodName)).Should().Equal(
            [CredentialMethod(module, SystemAssignedIdentityFactory).FullName],
            "CreateSystemAssigned defers to the identity factory and takes no other method's address");
    }

    [Fact]
    public void TableStorageCredential_IdentityFactory_ShouldOnlyBeReferencedByCreateSystemAssigned()
    {
        using var module = ReadModule(ApiAssembly);

        FactoryReferences(module.GetTypes(), SystemAssignedIdentityFactory).Should().Equal(
            [CredentialMethod(module, CreateSystemAssignedMethodName).FullName],
            "only CreateSystemAssigned, anywhere in the API, may reference the identity factory, not a same-named method elsewhere");
    }

    [Fact]
    public void TableStorageCredential_ShouldKeepTheHandedOverFactoryInItsLazy()
    {
        using var module = ReadModule(ApiAssembly);

        StoresTheFactoryInTheLazy(module.GetType(CredentialTypeName)).Should().BeTrue(
            "the only constructor must make the handed-over factory the factory of the Lazy it keeps, in a readonly field that nothing else in the credential or its nested types writes");
    }

    [Fact]
    public void TableStorageCredential_ShouldReadItsLazyIdentityOnlyInItsTokenMethods()
    {
        using var module = ReadModule(ApiAssembly);

        LazyValueReaders(CredentialTypes(module)).Should().BeEquivalentTo(
            CredentialTokenMethods(module),
            "only token requests may create the identity client, never construction or resolution");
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
        var identityFactory = CredentialMethod(module, SystemAssignedIdentityFactory);

        EagerIdentityCreation(CredentialTypes(module).SelectMany(t => t.Methods), identityFactory.Name).Should().BeEmpty(
            "the identity is created only by Lazy<T> on the first token request, never while resolving the credential");
    }

    [Fact]
    public void TableStorageCode_ShouldNotReferenceAUserAssignedIdentity()
    {
        using var module = ReadModule(ApiAssembly);
        var tableStorageTypes = module.GetTypes().Where(TableStorageSelection.MeetsRule).ToList();

        tableStorageTypes.Select(t => t.FullName).Should().Contain(
            [CredentialTypeName, AiRegistrationTypeName, RateLimitRegistrationTypeName],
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
            .Should().Contain(nameof(TableStorageRuleFixtures.KeylessClientOutsideTheFactory));

        // A derived client reaches the SDK constructor through `call .ctor`, not `newobj`.
        TableClientsBuiltOutsideTheFactory([NestedFixture(fixtures, nameof(TableStorageRuleFixtures.DerivedKeylessClient))])
            .Should().Equal(ConstructorName);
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

        EnvironmentReadSites(WithNestedTypes(reads)).Should().BeEquivalentTo(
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
    public void Rules_DetectAUserAssignedIdentityReferencedThroughADelegate()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        UserAssignedIdentityReferences([fixtures]).Should().Contain(
            [nameof(TableStorageRuleFixtures.UnusedSystemAssignedGetter), nameof(TableStorageRuleFixtures.UserAssignedByDelegate)]);
    }

    [Fact]
    public void Rules_DetectASdkTableClientRegistration()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        MethodsReferencing([fixtures], IsTableClientRegistration)
            .Should().Equal(nameof(TableStorageRuleFixtures.RegistersAConnectionStringClient));
    }

    [Fact]
    public void Rules_SelectNestedTypesByTheirTopLevelNamespace()
    {
        const string FixtureNamespacePattern = @"^RajFinancial\.Architecture\.Tests\.Fixtures\.TableStorageSelection$";
        const string NoNamespace = "(?!)";
        var fixtureAssembly = typeof(TableStorageRuleFixtures).Assembly;
        var nestedHelper = typeof(RegistrationWithNestedHelper.Helper).FullName;

        // The gap being closed: a namespace pattern does not select the nested helper.
        Types.InAssembly(fixtureAssembly).That().ResideInNamespaceMatching(FixtureNamespacePattern)
            .GetTypes().Select(t => t.FullName).Should().NotContain(nestedHelper);

        var result = Types.InAssembly(fixtureAssembly).That().MeetCustomRule(new TableStorageCode(FixtureNamespacePattern, []))
            .Should().NotHaveDependencyOnAny(ForbiddenCredentialTypes).GetResult();

        result.IsSuccessful.Should().BeFalse();
        result.FailingTypeNames.Select(AsReflectionName).Should().Equal(nestedHelper);

        // A type selected by exact top-level name (as AiServiceCollectionExtensions is) brings its
        // nested types too, while nothing else in its namespace is selected.
        var byType = new TableStorageCode(NoNamespace, [typeof(RegistrationWithNestedHelper).FullName!]);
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
        TableClientsWithoutTheResolvedCredential([fixtures]).Should().BeEquivalentTo(
            nameof(TableStorageRuleFixtures.KeylessClientOutsideTheFactory),
            nameof(TableStorageRuleFixtures.DiscardsTheResolvedCredential),
            nameof(TableStorageRuleFixtures.ChoosesBetweenCredentials),
            nameof(TableStorageRuleFixtures.ResolvesFromANonDiHelper));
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
        var impostor = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.Impostor)).Methods.Single();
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
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory))).Should().BeTrue();
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.SubstitutesTheFactory))).Should().BeFalse();
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReassignsTheFactory))).Should().BeFalse(
            "a parameter overwritten before the load no longer holds the factory handed over");
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheFactoryByReference))).Should().BeFalse(
            "a parameter whose address is taken can be overwritten through the reference");
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.AlsoAcceptsACredential))).Should().BeFalse(
            "a second constructor could build the wrapper around any ready-made credential");
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsAWritableLazy))).Should().BeFalse(
            "a Lazy field that isn't readonly could be replaced after construction");
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheLazyLater))).Should().BeFalse(
            "a method that writes the field through a reference replaces the Lazy after construction");
        StoresTheFactoryInTheLazy(NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheLazyFromANestedType))).Should().BeFalse(
            "a type nested in the wrapper, at any depth, that writes the field through a reference replaces the Lazy after construction");
        // The fixtures are what they claim: each differs from the control only in the way it lets the Lazy be replaced.
        var keepsWritable = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsAWritableLazy));
        keepsWritable.Fields.Single(f => f.Name == InnerFieldName).IsInitOnly.Should().BeFalse(
            "the fixture's field is the one that isn't readonly");
        AddressTakes(keepsWritable).Should().BeEmpty("the fixture writes its field only through the constructor store");
        var replacesLater = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheLazyLater));
        replacesLater.Fields.Single(f => f.Name == InnerFieldName).IsInitOnly.Should().BeTrue(
            "the fixture's field is readonly, so only its Replace method lets the Lazy be replaced");
        AddressTakes(replacesLater).Should().ContainSingle("the fixture replaces the Lazy through the field's address")
            .Which.Method.Name.Should().Be(nameof(TableStorageRuleFixtures.ReplacesTheLazyLater.Replace));
        var replacesNested = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReplacesTheLazyFromANestedType));
        replacesNested.Fields.Single(f => f.Name == InnerFieldName).IsInitOnly.Should().BeTrue(
            "the fixture's field is readonly, so only the nested type's method lets the Lazy be replaced");
        AddressTakes(replacesNested).Should().ContainSingle("the fixture replaces the Lazy through the field's address")
            .Which.Method.DeclaringType.FullName.Should().Be(
                replacesNested.FullName + "/" + nameof(TableStorageRuleFixtures.ReplacesTheLazyFromANestedType.Outer)
                + "/" + nameof(TableStorageRuleFixtures.ReplacesTheLazyFromANestedType.Outer.Swapper),
                "the write sits two nesting levels below the wrapper, so it needs the rule's traversal at any depth");
    }

    // Each instruction, in the fixture or in any type nested in it at any depth, that takes the address of the
    // fixture's inner field, with its method. Walks the nesting itself rather than through WithAllNestedTypes, so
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
            .Where(x => x.Instruction.OpCode.Code == Code.Ldflda && x.Instruction.Operand is FieldReference { Name: InnerFieldName })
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
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var twice = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice));
        var nested = NestedFixture(twice, nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.Nested));
        var create = twice.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.Create));
        var nestedCreate = nested.Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.Nested.Create));
        var alsoHandsItOut = twice.Methods.Single(
            m => m.Name == nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.AlsoHandsItOut));
        var fromAnotherType = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.CallsTheFactoryFromAnotherType))
            .Methods.Single(m => m.Name == nameof(TableStorageRuleFixtures.CallsTheFactoryFromAnotherType.CreateEagerly));

        nestedCreate.Name.Should().Be(create.Name, "the nested method shares the allowed method's simple name");
        FactoryReferences(module.GetTypes(), nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.CreateIdentity))
            .Should().BeEquivalentTo(
                [create.FullName, alsoHandsItOut.FullName, nestedCreate.FullName, fromAnotherType.FullName],
                "each referencing method in the whole assembly is reported by its exact signature, so neither a same-named one nor a caller in another type can pass as the allowed one");
        EagerIdentityCreation(
                [.. twice.Methods, .. nested.Methods], nameof(TableStorageRuleFixtures.ReferencesTheFactoryTwice.CreateIdentity))
            .Should().BeEmpty("all three only take the factory's address, which the eager-creation rule allows");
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
    public void Rules_DetectTheInnerCredentialReadOutsideTokenRequests()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);
        var keeps = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.KeepsTheFactory));
        var eager = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReadsTheFactoryEagerly));
        var overload = NestedFixture(fixtures, nameof(TableStorageRuleFixtures.ReadsThroughASameNamedOverload));

        // KeepsTheFactory is the control: only its accessor reads the Lazy.
        LazyValueReaders([keeps]).Should().Equal(keeps.Methods.Single(m => m.Name == "get_Inner").FullName);
        LazyValueReaders([eager]).Should().Equal(eager.Methods.Single(m => m.IsConstructor && !m.IsStatic).FullName);

        // The async override's state machine counts as the override itself; the same-named private
        // overload is reported on its own.
        var overloadReaders = LazyValueReaders(WithNestedTypes(overload)).ToList();
        TokenMethodOverrides(overload).Should().HaveCount(2).And.BeSubsetOf(overloadReaders);
        overloadReaders.Except(TokenMethodOverrides(overload)).Should().Equal(
            overload.Methods.Single(m => m.Name == GetTokenMethodName && !m.HasParameters).FullName);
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
        const string AddressOnly = "the fixture takes the method's address and never calls it";
        ReferencesTheOptionsOverload(Register(tokenOptions), GetTokenMethodName).Should().BeTrue();
        Register(contextFree).Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Should().ContainSingle(called => called.Name == GetTokenAsyncMethodName)
            .Which.Parameters.Select(p => p.ParameterType.FullName).Should().Equal(
                [TokenCredentialTypeName], "the helper builds the token context itself, so only its name marks the request");
        ReferencesTheOptionsOverload(Register(asyncTokenOptions), GetTokenAsyncMethodName).Should().BeTrue();
        TokenMethodReferenceOpCodes(Register(pointer), GetTokenMethodName)
            .Should().Equal([OpCodes.Ldvirtftn], AddressOnly);
        TokenMethodReferenceOpCodes(Register(asyncPointer), GetTokenAsyncMethodName)
            .Should().Equal([OpCodes.Ldvirtftn], AddressOnly);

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
        ManagedIdentityConstructionSites([systemAssigned]).Should().Equal(Site(systemAssigned.FullName, ConstructorName));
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
        ManagedIdentityViolations(userAssigned.Methods).Should().Equal(ConstructorName);
    }

    [Fact]
    public void Rules_DetectAManagedIdentityNotBuiltFromTheSystemAssignedArgument()
    {
        using var module = ReadModule(typeof(TableStorageRuleFixtures).Assembly);
        var fixtures = module.GetType(typeof(TableStorageRuleFixtures).FullName);

        ManagedIdentityViolations(fixtures.Methods).Should().BeEquivalentTo(
            nameof(TableStorageRuleFixtures.UnusedSystemAssignedGetter),
            nameof(TableStorageRuleFixtures.ClientIdOverload),
            nameof(TableStorageRuleFixtures.ChoosesBetweenIdentities));
    }

    private const string ServiceProviderExtensionsTypeName = "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";
    private const string ManagedIdentityIdTypeName = "Azure.Identity.ManagedIdentityId";
    private const string ManagedIdentityCredentialTypeName = "Azure.Identity.ManagedIdentityCredential";
    private const string TokenCredentialTypeName = "Azure.Core.TokenCredential";
    private const string UriTypeName = "System.Uri";
    private const string ConstructorName = ".ctor";
    private const string FuncOfTokenCredentialTypeName = "System.Func`1<Azure.Core.TokenCredential>";
    private const string LazyOfTokenCredentialTypeName = "System.Lazy`1<Azure.Core.TokenCredential>";
    private const string InnerFieldName = "inner";
    private const string LazyValueGetterName = "get_Value";
    private const string GetTokenMethodName = "GetToken";
    private const string GetTokenAsyncMethodName = "GetTokenAsync";
    private const string TokenRequestContextTypeName = "Azure.Core.TokenRequestContext";
    private const string CancellationTokenTypeName = "System.Threading.CancellationToken";
    private const string UserAssignedFactoryPrefix = "FromUserAssigned";
    private static readonly string TableClientRegistrationTypeName = typeof(Microsoft.Extensions.Azure.TableClientBuilderExtensions).FullName!;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> StateMachineAttributeTypeNames =
    [
        typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute).FullName!,
        typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute).FullName!,
        typeof(System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute).FullName!,
    ];
    private const string DelegateInvokeMethod = "Invoke";
    private const string FuncTypeNamePrefix = "System.Func`";
    private const char CecilNestedTypeSeparator = '/';
    private const char ReflectionNestedTypeSeparator = '+';
    private static readonly char[] NestedTypeSeparators = [CecilNestedTypeSeparator, ReflectionNestedTypeSeparator];
    private static readonly string[] TableClientTypeNames = ["Azure.Data.Tables.TableServiceClient", "Azure.Data.Tables.TableClient"];
    private static readonly string[] KeyOrSasCredentialTypeNames =
        [TableSharedKeyCredentialTypeName, AzureNamedKeyCredentialTypeName, AzureSasCredentialTypeName];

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
        cecilName.Replace(CecilNestedTypeSeparator, ReflectionNestedTypeSeparator);

    private static IEnumerable<(MethodDefinition Method, Instruction Construction)> TableClientSites(
        IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions
                .Where(i => (i.OpCode == OpCodes.Newobj || i.OpCode == OpCodes.Call)
                            && i.Operand is MethodReference { Name: ConstructorName } ctor
                            && TableClientTypeNames.Contains(ctor.DeclaringType.FullName))
                .Select(i => (m, i)));

    private static Collection<ParameterDefinition> ConstructorParameters(Instruction construction) =>
        ((MethodReference)construction.Operand).Parameters;

    private static IEnumerable<(MethodDefinition Method, Instruction Construction)> TokenCredentialTableClientSites(
        IEnumerable<TypeDefinition> types) =>
        TableClientSites(types).Where(s =>
            ConstructorParameters(s.Construction).Any(p => p.ParameterType.FullName == TokenCredentialTypeName));

    private static IEnumerable<string> TableClientsBuiltOutsideTheFactory(IEnumerable<TypeDefinition> types) =>
        TokenCredentialTableClientSites(types)
            .Where(s => s.Method.DeclaringType.FullName != ClientFactoryTypeName)
            .Select(s => s.Method.Name);

    private static IEnumerable<string> TableClientsWithoutTheResolvedCredential(IEnumerable<TypeDefinition> types) =>
        TokenCredentialTableClientSites(types)
            .Where(s => CredentialArgument(s.Method, s.Construction) is not { OpCode.Code: Code.Call, Operand: MethodReference call }
                        || !IsResolveTableStorageCredential(call))
            .Select(s => s.Method.Name);

    // The instruction that pushes the TokenCredential argument of a Table client construction,
    // found by walking back over the later arguments. Returns null (the rule then fails closed)
    // unless every later argument is a single simple load and no walked instruction can be
    // reached by a jump, so the pushed value cannot come from another path.
    private static Instruction? CredentialArgument(MethodDefinition method, Instruction construction) =>
        ArgumentPusher(
            method,
            construction,
            ConstructorParameters(construction).ToList().FindIndex(p => p.ParameterType.FullName == TokenCredentialTypeName));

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
            targets.UnionWith(new[] { handler.TryStart, handler.HandlerStart, handler.FilterStart }.OfType<Instruction>());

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
                            || (parameters.Any(p => p.ParameterType.FullName == UriTypeName)
                                && parameters.All(p => p.ParameterType.FullName != TokenCredentialTypeName))))
            .Select(s => s.Method);

    // Overloads with no endpoint and no credential parameter: the connection-string overloads (whose
    // key or SAS lives in the string), plus any parameterless base constructor.
    private static IEnumerable<string> ConnectionStringTableClientSites(IEnumerable<TypeDefinition> types) =>
        TableClientSites(types)
            .Where(s => ConstructorParameters(s.Construction).All(p =>
                p.ParameterType.FullName != UriTypeName
                && p.ParameterType.FullName != TokenCredentialTypeName
                && !KeyOrSasCredentialTypeNames.Contains(p.ParameterType.FullName)))
            .Select(s => SourceMethod(s.Method).FullName)
            .Distinct();

    // Microsoft DI's ServiceProviderServiceExtensions.GetRequiredService<TableStorageCredential>(IServiceProvider),
    // matched by declaring type and signature so a same-named helper cannot stand in for it.
    private static bool IsResolveTableStorageCredential(MethodReference call) =>
        call is GenericInstanceMethod { Name: "GetRequiredService" } generic
        && generic.DeclaringType.FullName == ServiceProviderExtensionsTypeName
        && generic.ElementMethod.Parameters is [{ ParameterType.FullName: "System.IServiceProvider" }]
        && generic.GenericArguments is [{ FullName: CredentialTypeName }];

    // The credential type plus its compiler-generated nested types (lambdas, async state machines).
    private static List<TypeDefinition> CredentialTypes(ModuleDefinition module) =>
        module.GetTypes().Where(t => TopLevelName(t.FullName) == CredentialTypeName).ToList();

    private static MethodDefinition CredentialMethod(ModuleDefinition module, string name) =>
        module.GetType(CredentialTypeName).Methods.Single(m => m.Name == name);

    private static List<string> CredentialTokenMethods(ModuleDefinition module)
    {
        var tokenMethods = TokenMethodOverrides(module.GetType(CredentialTypeName)).ToList();
        tokenMethods.Should().HaveCount(2, "the credential overrides GetToken and GetTokenAsync");
        return tokenMethods;
    }

    private static IEnumerable<string> CredentialConstructionSites(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Newobj && i.Operand is MethodReference ctor && ctor.DeclaringType.FullName == CredentialTypeName))
            .Select(SiteOf);

    private static IEnumerable<string> ManagedIdentityConstructionSites(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(IsManagedIdentityConstruction))
            .Select(SiteOf);

    private static string SiteOf(MethodDefinition method) => Site(method.DeclaringType.FullName, method.Name);

    // A method as Cecil's full names write it: Type::Method.
    private static string Site(string typeName, string methodName) => $"{typeName}::{methodName}";

    // A construction is either newobj or a derived type's base-constructor call.
    private static bool IsManagedIdentityConstruction(Instruction instruction) =>
        (instruction.OpCode == OpCodes.Newobj
         || (instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference { Name: ConstructorName }))
        && instruction.Operand is MethodReference ctor
        && ctor.DeclaringType.FullName == ManagedIdentityCredentialTypeName;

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
        && parameter.ParameterType.FullName == ManagedIdentityIdTypeName
        && construction.Previous is { OpCode.Code: Code.Call, Operand: MethodReference getter }
        && getter.DeclaringType.FullName == ManagedIdentityIdTypeName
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
                     && i.Operand is MethodReference { Parameters: [{ ParameterType.FullName: FuncOfTokenCredentialTypeName }] } ctor
                     && ctor.DeclaringType.FullName == wrapperTypeName))
        {
            var createDelegate = construction.Previous;
            var pointer = createDelegate?.Previous;
            var target = pointer?.Previous;
            yield return createDelegate is { OpCode.Code: Code.Newobj, Operand: MethodReference { DeclaringType.FullName: FuncOfTokenCredentialTypeName } }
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

    // Whether the wrapper's only instance constructor takes a Func<TokenCredential> and stores that
    // parameter, unmodified, as the factory of the Lazy<TokenCredential> in its inner field without
    // chaining to another wrapper constructor, and whether that store is the only write the field ever
    // gets: the field is a readonly instance Lazy<TokenCredential>, and no other instruction in the
    // wrapper or in any type nested in it, the constructor included, stores to it or takes its address.
    // "Unmodified": the constructor never writes the parameter or takes its address, so the loaded value
    // is the one handed over.
    private static bool StoresTheFactoryInTheLazy(TypeDefinition wrapper)
    {
        if (wrapper.Methods.Where(m => m.IsConstructor && !m.IsStatic).ToList()
            is not [{ Parameters: [{ ParameterType.FullName: FuncOfTokenCredentialTypeName }] } ctor])
            return false;

        if (wrapper.Fields.Where(f => f.Name == InnerFieldName).ToList()
            is not [{ IsStatic: false, IsInitOnly: true, FieldType.FullName: LazyOfTokenCredentialTypeName } innerField])
            return false;

        var instructions = ctor.Body.Instructions;
        var stores = instructions
            .Where(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: InnerFieldName }).ToList();
        var chains = instructions.Any(i => i.OpCode == OpCodes.Call
            && i.Operand is MethodReference { Name: ConstructorName } called && called.DeclaringType.FullName == wrapper.FullName);
        return !chains
               && !WritesOrAddressesParameter(ctor, 0)
               && stores is [{ Previous: { OpCode.Code: Code.Newobj, Operand: MethodReference { DeclaringType.FullName: LazyOfTokenCredentialTypeName } } lazy }]
               && FieldWrites(wrapper, innerField).ToList() is [var onlyWrite] && onlyWrite == stores[0]
               && !BranchTargets(ctor).Contains(stores[0])
               && ArgumentPusher(ctor, lazy, 0) is { } factory
               && LoadsParameter(factory, ctor, 0);
    }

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

    // The source methods (exact signatures) that read Lazy<TokenCredential>.Value.
    private static IEnumerable<string> LazyValueReaders(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference { Name: LazyValueGetterName } called
                && called.DeclaringType.FullName == LazyOfTokenCredentialTypeName))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    // The source methods (exact signatures) that request a token: any reference (a call or a method
    // pointer) to a method named GetToken or GetTokenAsync, whatever its declaring type or parameters.
    // That covers the TokenRequestContext overloads, Azure.Core's GetTokenOptions overloads (inherited
    // from System.ClientModel's AuthenticationTokenProvider) and same-named helpers, whether their
    // context is a later parameter or is built inside them.
    private static IEnumerable<string> TokenRequestCallers(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(t => t.Methods)
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference { Name: GetTokenMethodName or GetTokenAsyncMethodName }))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

    // The exact signatures of the type's overrides of TokenCredential.GetToken and GetTokenAsync. A
    // same-named overload is not an override, and an override's signature cannot be reused.
    private static IEnumerable<string> TokenMethodOverrides(TypeDefinition type) =>
        type.Methods
            .Where(m => m is { IsVirtual: true, IsNewSlot: false, Name: GetTokenMethodName or GetTokenAsyncMethodName }
                && m.Parameters.Select(p => p.ParameterType.FullName)
                    .SequenceEqual([TokenRequestContextTypeName, CancellationTokenTypeName]))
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

    private static IEnumerable<TypeDefinition> WithNestedTypes(TypeDefinition type) => [type, .. type.NestedTypes];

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
    // address for a delegate) or invoking a Func themselves instead of leaving that to Lazy<T>.
    private static IEnumerable<string> EagerIdentityCreation(IEnumerable<MethodDefinition> methods, string factoryName) =>
        methods.Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference target
                && ((target.Name == factoryName && i.OpCode != OpCodes.Ldftn)
                    || (target.Name == DelegateInvokeMethod
                        && target.DeclaringType.FullName.StartsWith(FuncTypeNamePrefix, StringComparison.Ordinal)))))
            .Select(m => m.Name);

    private static string TopLevelName(string typeName) =>
        typeName.Split(NestedTypeSeparators)[0];

    // Methods that reference a ManagedIdentityId.FromUserAssigned* factory in any way: a call, or a
    // method pointer (ldftn) behind a delegate whose Invoke would call it.
    private static IEnumerable<string> UserAssignedIdentityReferences(IEnumerable<TypeDefinition> types) =>
        MethodsReferencing(types, target =>
            target.DeclaringType.FullName == ManagedIdentityIdTypeName
            && target.Name.StartsWith(UserAssignedFactoryPrefix, StringComparison.Ordinal));

    private static bool IsTableClientRegistration(MethodReference target) =>
        target.DeclaringType.FullName == TableClientRegistrationTypeName;

    // The names of the methods with any instruction (call, newobj or method pointer) whose operand matches.
    private static IEnumerable<string> MethodsReferencing(IEnumerable<TypeDefinition> types, Func<MethodReference, bool> matches) =>
        MethodsWithAReference(types, matches).Select(m => m.Name).Distinct();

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
            .Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference target
                && target.DeclaringType.FullName == EnvironmentTypeName
                && EnvironmentVariableReaders.Contains(target.Name)))
            .Select(m => SourceMethod(m).FullName)
            .Distinct();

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
