using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Azure.Core;
using Azure.Core.Extensions;
using Azure.Data.Tables;
using Azure.Identity;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Architecture.Tests.Fixtures;

/// <summary>
/// Deliberately non-compliant code read as IL by <c>TableStorageCredentialInvariantsTests</c> to
/// prove its rules detect violations. Never executed; lives outside the API assembly and its
/// namespaces on purpose.
/// </summary>
internal static class TableStorageRuleFixtures
{
    // A fictitious account of its own, independent of the Api.Tests endpoints (a separate assembly).
    private const string FIXTURE_ACCOUNT = "examplearchfake01";
    private const string FIXTURE_ENDPOINT = "https://" + FIXTURE_ACCOUNT + ".table.core.windows.net/";
    private const string FIXTURE_KEY = "not-a-key";
    private const string FIXTURE_CLIENT_ID = "00000000-0000-0000-0000-000000000000";

    internal static TableServiceClient KeylessClientOutsideTheFactory(TokenCredential credential) =>
        new(new Uri(FIXTURE_ENDPOINT), credential);

    internal static TableServiceClient SharedKeyClient() =>
        new(new Uri(FIXTURE_ENDPOINT), new TableSharedKeyCredential(FIXTURE_ACCOUNT, FIXTURE_KEY));

    internal static TableServiceClient SasInUriServiceClient(Uri endpointWithSas) => new(endpointWithSas);

    internal static TableClient SasInUriTableClient(Uri endpointWithSas) => new(endpointWithSas);

    // Connection-string clients outside the two legacy factories (the string may carry a key or SAS).
    internal static TableServiceClient ConnectionStringClientOutsideTheLegacyFactories(string connectionString) =>
        new(connectionString);

    internal static TableClient ConnectionStringTableClient(string connectionString) => new(connectionString, "examplefake");

    // Same-named factories with other signatures than the pinned legacy ones.
    internal static class SameNamedLegacyFactories
    {
        internal static TableServiceClient CreateConnectionStringClient(string connectionString) => new(connectionString);

        internal static TableServiceClient CreateConnectionStringClient(string connectionString, TableClientOptions options) =>
            new(connectionString, options);
    }

    // Direct environment reads the legacy-factory confinement rule must report: each reading method
    // and overload, a read inside a lambda (reported as the lambda itself) and a read after an await
    // (reported as the async method). AnotherEnvironmentMember reads no variable and is the control.
    internal static class ReadsTheEnvironment
    {
        internal static string? Variable(string name) => Environment.GetEnvironmentVariable(name);

        internal static string? ProcessVariable(string name) =>
            Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Process);

        internal static System.Collections.IDictionary AllVariables() => Environment.GetEnvironmentVariables();

        internal static System.Collections.IDictionary AllProcessVariables() =>
            Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Process);

        internal static string Expanded(string name) => Environment.ExpandEnvironmentVariables(name);

        internal static Func<string?> InALambda(string name) => () => Environment.GetEnvironmentVariable(name);

        internal static async Task<string?> AfterAnAwaitAsync(string name)
        {
            await Task.Yield();
            return Environment.GetEnvironmentVariable(name);
        }

        internal static int AnotherEnvironmentMember() => Environment.ProcessorCount;
    }

    // Token-exchange guards for the rule that pins the only other environment read (AB#674 D2): it must
    // report another variable, a caller-supplied name, another overload, an extra read, a name chosen on a
    // branch that merges into the call, all variables and an expansion. ReadsTheTokenFile is the compliant
    // control.
    internal static class TokenExchangeGuards
    {
        internal const string TokenFileVariable = "AZURE_FEDERATED_TOKEN_FILE";
        internal const string ClientIdVariable = "AZURE_CLIENT_ID";
        internal const string TenantIdVariable = "AZURE_TENANT_ID";
        internal const string ExpandedTokenFile = "%" + TokenFileVariable + "%";

        internal static bool ReadsTheTokenFile() => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TokenFileVariable));

        internal static bool ReadsAnotherVariable() => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ClientIdVariable));

        internal static bool ReadsACallersVariable(string name) => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name));

        internal static bool ReadsTheTokenFileForTheMachine() =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TokenFileVariable, EnvironmentVariableTarget.Machine));

        internal static bool ReadsTheTokenFileAndAnother() =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TokenFileVariable))
            && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TenantIdVariable));

        // Compiles to two literals merging at the call, and the one just before the call is the token file, so
        // only the branch-target check reports it.
        internal static bool ReadsAMergedVariable(bool tokenFile) =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(tokenFile ? TokenFileVariable : ClientIdVariable));

        internal static bool ReadsAllVariables() => Environment.GetEnvironmentVariables().Contains(TokenFileVariable);

        internal static bool ExpandsTheTokenFile() => Environment.ExpandEnvironmentVariables(ExpandedTokenFile) != ExpandedTokenFile;
    }

    // A guard that reads the token file as the rule requires but hides another read two types down, which a rule that
    // looked only one level into the guard would miss.
    internal static class GuardWithADeepRead
    {
        internal static bool IsTokenExchangeConfigured() =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TokenExchangeGuards.TokenFileVariable));

        internal static class OneLevelDown
        {
            internal static class TwoLevelsDown
            {
                internal static string? ReadsTheClientId() => Environment.GetEnvironmentVariable(TokenExchangeGuards.ClientIdVariable);
            }
        }
    }

    // A user-assigned identity factory referenced only as a method group (ldftn), never called directly.
    internal static Func<string, ManagedIdentityId> UserAssignedByDelegate() => ManagedIdentityId.FromUserAssignedClientId;

    // Registers a connection-string Table client through the SDK's client-factory extension. Azure.Core's
    // configuration-driven registrations are evaluation-only (SCME0002), so their fixtures are emitted in memory
    // instead (TableStorageInMemoryRuleFixtures.ConfigurationDrivenSurface).
    internal static IAzureClientBuilder<TableServiceClient, TableClientOptions> RegistersAConnectionStringClient<TBuilder>(
        TBuilder builder, string connectionString)
        where TBuilder : IAzureClientFactoryBuilder =>
        builder.AddTableServiceClient(connectionString);

    internal static ManagedIdentityCredential UnusedSystemAssignedGetter()
    {
        _ = ManagedIdentityId.SystemAssigned;
        return new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(FIXTURE_CLIENT_ID));
    }

    internal static ManagedIdentityCredential ChoosesBetweenIdentities(ManagedIdentityId other, bool useSystemAssigned) =>
        new(useSystemAssigned ? ManagedIdentityId.SystemAssigned : other);

    internal static TableServiceClient DiscardsTheResolvedCredential(IServiceProvider services, TokenCredential other)
    {
        _ = services.GetRequiredService<TableStorageCredential>();
        return new TableServiceClient(new Uri(FIXTURE_ENDPOINT), other);
    }

    internal static TableServiceClient ChoosesBetweenCredentials(IServiceProvider services, TokenCredential other, bool useOther) =>
        new(new Uri(FIXTURE_ENDPOINT),
            useOther ? other : services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient UsesTheResolvedCredential(IServiceProvider services) =>
        new(new Uri(FIXTURE_ENDPOINT), services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient ResolvesFromANonDiHelper(IServiceProvider services) =>
        new(new Uri(FIXTURE_ENDPOINT), NonDiResolver.GetRequiredService<TableStorageCredential>(services));

    internal static ManagedIdentityCredential Compliant() =>
        new(ManagedIdentityId.SystemAssigned);

    // Builds the system-assigned identity, then returns a different credential.
    internal static TokenCredential DiscardsTheIdentity()
    {
        _ = new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
        return OtherFactory();
    }

    internal static Func<ManagedIdentityCredential> DefersTheIdentity() => Compliant;

    internal static KeepsTheFactory HandsOverTheFactory() => new(new Func<TokenCredential>(Compliant));

    // Hands the right factory over in its only construction of the wrapper, then discards the wrapper
    // and returns nothing.
    internal static KeepsTheFactory? DiscardsTheWrapper()
    {
        _ = new KeepsTheFactory(new Func<TokenCredential>(Compliant));
        return null;
    }

    // Takes the right factory's address, but hands another factory over. GC.KeepAlive keeps the unused
    // delegate in the IL; the compiler drops a discarded one.
    internal static KeepsTheFactory HandsOverAnotherFactory()
    {
        GC.KeepAlive(new Func<TokenCredential>(Compliant));
        return new(new Func<TokenCredential>(OtherFactory));
    }

    internal static KeepsTheFactory HandsOverACachedDelegate() => new(Compliant);

    internal static KeepsTheFactory HandsOverASameNamedFactory() =>
        new(new Func<TokenCredential>(TableStorageRuleImpostor.Compliant));

    // Hands over the right factory, but also takes another method's address (kept in the IL by
    // GC.KeepAlive, as above).
    internal static KeepsTheFactory AlsoTakesAnotherMethodsAddress()
    {
        GC.KeepAlive(new Func<TokenCredential>(OtherFactory));
        return new(new Func<TokenCredential>(Compliant));
    }

    internal static TokenCredential OtherFactory() => throw new NotSupportedException();

    // Builds two system-assigned identities and returns the second.
    internal static ManagedIdentityCredential BuildsTwoIdentities()
    {
        _ = new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
        return new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
    }

    // Builds the production credential around another factory, outside CreateSystemAssigned.
    internal static TableStorageCredential CredentialOutsideCreateSystemAssigned() =>
        new(new Func<TokenCredential>(OtherFactory));

    // The identity factory referenced from several places, and a wrapper whose factory field isn't readonly, are
    // emitted by TableStorageInMemoryRuleFixtures: their source shapes are what an analyzer flags.

    // Wrappers that keep the handed-over factory: KeepsTheFactory is the compliant control.
    internal sealed class KeepsTheFactory
    {
        private readonly Func<TokenCredential> createInner;

        internal KeepsTheFactory(Func<TokenCredential> createInner) => this.createInner = createInner;

        internal TokenCredential Inner => createInner();
    }

    // Stores a factory loaded from a field (a simple load, like the parameter) instead of its parameter.
    internal sealed class SubstitutesTheFactory
    {
        private static readonly Func<TokenCredential> Substitute = OtherFactory;
        private readonly Func<TokenCredential> createInner;

        internal SubstitutesTheFactory(Func<TokenCredential> createInner)
        {
            ArgumentNullException.ThrowIfNull(createInner);
            this.createInner = Substitute;
        }

        internal TokenCredential Inner => createInner();
    }

    // Stores its parameter, but only after overwriting it.
    internal sealed class ReassignsTheFactory
    {
        private readonly Func<TokenCredential> createInner;

        internal ReassignsTheFactory(Func<TokenCredential> createInner)
        {
            ArgumentNullException.ThrowIfNull(createInner);
            createInner = OtherFactory;
            this.createInner = createInner;
        }

        internal TokenCredential Inner => createInner();
    }

    // Lets another method overwrite its parameter through a reference before storing it.
    internal sealed class ReplacesTheFactoryByReference
    {
        private readonly Func<TokenCredential> createInner;

        internal ReplacesTheFactoryByReference(Func<TokenCredential> createInner)
        {
            Replace(ref createInner);
            this.createInner = createInner;
        }

        internal TokenCredential Inner => createInner();

        private static void Replace(ref Func<TokenCredential> factory) => factory = OtherFactory;
    }

    // Keeps the handed-over factory, but a second constructor accepts any ready-made credential.
    internal sealed class AlsoAcceptsACredential
    {
        private readonly Func<TokenCredential> createInner;

        internal AlsoAcceptsACredential(Func<TokenCredential> createInner) => this.createInner = createInner;

        internal AlsoAcceptsACredential(TokenCredential credential) => createInner = () => credential;

        internal TokenCredential Inner => createInner();
    }

    // Keeps the handed-over factory in a readonly field, but a method later replaces it through a reference to that
    // field.
    internal sealed class ReplacesTheFactoryLater
    {
        private readonly Func<TokenCredential> createInner;

        internal ReplacesTheFactoryLater(Func<TokenCredential> createInner) => this.createInner = createInner;

        internal TokenCredential Inner => createInner();

        internal void Replace() => Unsafe.AsRef(in createInner) = OtherFactory;
    }

    // Keeps the handed-over factory in a readonly field, but a type nested two levels inside it later replaces it
    // through a reference to that field.
    internal sealed class ReplacesTheFactoryFromANestedType
    {
        private readonly Func<TokenCredential> createInner;

        internal ReplacesTheFactoryFromANestedType(Func<TokenCredential> createInner) => this.createInner = createInner;

        internal TokenCredential Inner => createInner();

        internal static class Outer
        {
            internal static class Swapper
            {
                internal static void Replace(ReplacesTheFactoryFromANestedType wrapper) =>
                    Unsafe.AsRef(in wrapper.createInner) = OtherFactory;
            }
        }
    }

    // Keeps the handed-over factory exactly like the control, but its constructor can return before the
    // store and leave the factory unset.
    internal sealed class ReturnsBeforeKeepingTheFactory
    {
        private readonly Func<TokenCredential>? createInner;

        internal ReturnsBeforeKeepingTheFactory(Func<TokenCredential>? createInner)
        {
            if (createInner is null)
                return;

            this.createInner = createInner;
        }

        internal TokenCredential? Inner => createInner?.Invoke();
    }

    // Keeps the handed-over factory exactly like the control, but also copies it to a second field that a getter
    // hands out.
    internal sealed class CopiesTheFactory
    {
        private readonly Func<TokenCredential> createInner;
        private readonly Func<TokenCredential> copy;

        internal CopiesTheFactory(Func<TokenCredential> createInner)
        {
            this.createInner = createInner;
            copy = createInner;
        }

        internal TokenCredential Inner => createInner();

        internal Func<TokenCredential> Copy => copy;
    }

    // Keeps the handed-over factory exactly like the control, but first hands it, with the name the compiler would pass
    // to ArgumentNullException.ThrowIfNull, to a method with ThrowIfNull's parameters that keeps it.
    internal sealed class PassesTheFactoryOn
    {
        private readonly Func<TokenCredential> createInner;

        internal PassesTheFactoryOn(Func<TokenCredential> createInner)
        {
            Keep(createInner, nameof(createInner));
            this.createInner = createInner;
        }

        internal static (object Factory, string Name)? Kept { get; private set; }

        internal TokenCredential Inner => createInner();

        internal static void Keep(object factory, string name) => Kept = (factory, name);
    }

    // Keeps the handed-over factory but creates the inner credential while being constructed.
    internal sealed class InvokesTheFactoryEagerly
    {
        private readonly Func<TokenCredential> createInner;

        internal InvokesTheFactoryEagerly(Func<TokenCredential> createInner)
        {
            this.createInner = createInner;
            _ = createInner();
        }

        internal Func<TokenCredential> Factory => createInner;
    }

    // Requests a token while being constructed (a warm-up), so resolving it would do identity work.
    internal sealed class RequestsATokenWhenConstructed : TokenCredential
    {
        internal RequestsATokenWhenConstructed() =>
            _ = GetToken(new TokenRequestContext([TableStorageCredential.StorageScope]), CancellationToken.None);

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    // Derived identities: the compliant control passes the system-assigned identity to the base constructor.
    internal sealed class DerivedSystemAssignedIdentity() : ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);

    // Its overrides invoke the factory (the async one through its state machine), and so does a
    // same-named private overload that the constructor calls eagerly.
    internal sealed class InvokesThroughASameNamedOverload : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;

        internal InvokesThroughASameNamedOverload(Func<TokenCredential> createInner)
        {
            this.createInner = createInner;
            _ = GetToken();
        }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            createInner().GetToken(requestContext, cancellationToken);

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            await createInner().GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);

        private TokenCredential GetToken() => createInner();
    }

    // Identities and their token requests: AsksANewIdentityPerRequest is the compliant control, creating an identity
    // in each override and asking it for a token straight away, as the production credential does.
    internal sealed class AsksANewIdentityPerRequest : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;

        internal AsksANewIdentityPerRequest(Func<TokenCredential> createInner) => this.createInner = createInner;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            createInner().GetToken(requestContext, cancellationToken);

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            await createInner().GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
    }

    // Keeps the first identity it creates and asks it for every later token.
    internal sealed class KeepsTheCreatedIdentity : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;
        private TokenCredential? created;

        internal KeepsTheCreatedIdentity(Func<TokenCredential> createInner) => this.createInner = createInner;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            (created ??= createInner()).GetToken(requestContext, cancellationToken);

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            await (created ??= createInner()).GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
    }

    // Passes the identity it creates through another method, which could keep it, before asking it for a token.
    internal sealed class HandsTheCreatedIdentityOn : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;

        internal HandsTheCreatedIdentityOn(Func<TokenCredential> createInner) => this.createInner = createInner;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            Pass(createInner()).GetToken(requestContext, cancellationToken);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static TokenCredential Pass(TokenCredential identity) => identity;
    }

    // Passes the identity it creates, followed by the request's two arguments, to another method that asks it for the
    // token: the two loads after the invocation are those of a token request, but the call they feed is not one.
    internal sealed class HandsTheCreatedIdentityOnWithTheRequest : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;

        internal HandsTheCreatedIdentityOnWithTheRequest(Func<TokenCredential> createInner) => this.createInner = createInner;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            Ask(createInner(), requestContext, cancellationToken);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static AccessToken Ask(TokenCredential identity, TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            identity.GetToken(requestContext, cancellationToken);
    }

    // Hands the factory itself to another method, which returns the identity it creates.
    internal sealed class HandsTheFactoryOut : TokenCredential
    {
        private readonly Func<TokenCredential> createInner;

        internal HandsTheFactoryOut(Func<TokenCredential> createInner) => this.createInner = createInner;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            Run(createInner).GetToken(requestContext, cancellationToken);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        internal static TokenCredential Run(Func<TokenCredential> factory) => factory();
    }

    internal sealed class DerivedUserAssignedIdentity()
        : ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(FIXTURE_CLIENT_ID));

    // Warms the credential up while registering it.
    internal static TokenCredential WarmsUpTheCredential(TokenCredential credential)
    {
        _ = credential.GetToken(new TokenRequestContext([TableStorageCredential.StorageScope]), CancellationToken.None);
        return credential;
    }

    // Warms the credential up through Azure.Core's System.ClientModel overload, which takes
    // GetTokenOptions instead of a TokenRequestContext.
    internal static class WarmsUpThroughTokenOptions
    {
        internal static TokenCredential Register(TokenCredential credential, GetTokenOptions options)
        {
            _ = credential.GetToken(options, CancellationToken.None);
            return credential;
        }
    }

    // The same through the asynchronous GetTokenOptions overload.
    internal static class WarmsUpThroughAsyncTokenOptions
    {
        internal static ValueTask<AuthenticationToken> Register(TokenCredential credential, GetTokenOptions options) =>
            credential.GetTokenAsync(options, CancellationToken.None);
    }

    // Warms the credential up through a same-named helper of another type whose context is not its
    // first parameter, so the scanned type holds only the call site.
    internal static class WarmsUpThroughAForwardingHelper
    {
        internal static TokenCredential Register(TokenCredential credential)
        {
            _ = TokenForwarder.GetToken(credential, new TokenRequestContext([TableStorageCredential.StorageScope]));
            return credential;
        }
    }

    // The forwarding helper, outside the scanned fixture type as a shared utility would be.
    internal static class TokenForwarder
    {
        internal static AccessToken GetToken(TokenCredential credential, TokenRequestContext context) =>
            credential.GetToken(context, CancellationToken.None);
    }

    // Warms the credential up through a same-named helper whose signature carries no token context at
    // all: it builds the context itself, so only the name marks the call site as a token request.
    internal static class WarmsUpThroughAContextFreeHelper
    {
        internal static ValueTask<AccessToken> Register(TokenCredential credential) =>
            ScopedTokenForwarder.GetTokenAsync(credential);
    }

    // The context-free helper, outside the scanned fixture type as a shared utility would be.
    internal static class ScopedTokenForwarder
    {
        internal static ValueTask<AccessToken> GetTokenAsync(TokenCredential credential) =>
            credential.GetTokenAsync(new TokenRequestContext([TableStorageCredential.StorageScope]), CancellationToken.None);
    }

    // Takes the token method's address for a delegate instead of calling it.
    internal static class WarmsUpThroughAMethodPointer
    {
        internal static Func<TokenRequestContext, CancellationToken, AccessToken> Register(TokenCredential credential) =>
            credential.GetToken;
    }

    // The same for the asynchronous token method.
    internal static class WarmsUpThroughAnAsyncMethodPointer
    {
        internal static Func<TokenRequestContext, CancellationToken, ValueTask<AccessToken>> Register(TokenCredential credential) =>
            credential.GetTokenAsync;
    }

    // Keeps a deferred delegate but also creates the identity eagerly.
    internal static Func<ManagedIdentityCredential> EagerlyCreatesTheIdentity()
    {
        _ = Compliant();
        return Compliant;
    }

    internal static ManagedIdentityCredential InvokesTheFactoryDelegate()
    {
        Func<ManagedIdentityCredential> factory = Compliant;
        return factory();
    }

    internal sealed class DerivedKeylessClient(Uri endpoint, TokenCredential credential)
        : TableServiceClient(endpoint, credential);

    internal sealed class DerivedSharedKeyClient(Uri endpoint)
        : TableServiceClient(endpoint, new TableSharedKeyCredential(FIXTURE_ACCOUNT, FIXTURE_KEY));

    // Same name and generic shape as Microsoft DI's extension, but not DI: the rule must reject it.
    internal static class NonDiResolver
    {
        internal static T GetRequiredService<T>(IServiceProvider services)
            where T : class =>
            (T)services.GetService(typeof(object))!;
    }
}

/// <summary>
/// Declares a factory with the same name and signature as <see cref="TableStorageRuleFixtures.Compliant"/> on
/// another type, so only the declaring type tells them apart. Never executed.
/// </summary>
internal static class TableStorageRuleImpostor
{
    internal static ManagedIdentityCredential Compliant() => throw new NotSupportedException();
}
