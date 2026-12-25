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
    private const string FixtureAccount = "examplearchfake01";
    private const string FixtureEndpoint = "https://" + FixtureAccount + ".table.core.windows.net/";
    private const string FixtureKey = "not-a-key";
    private const string FixtureClientId = "00000000-0000-0000-0000-000000000000";

    internal static TableServiceClient KeylessClientOutsideTheFactory(TokenCredential credential) =>
        new(new Uri(FixtureEndpoint), credential);

    internal static TableServiceClient SharedKeyClient() =>
        new(new Uri(FixtureEndpoint), new TableSharedKeyCredential(FixtureAccount, FixtureKey));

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

    // A user-assigned identity factory referenced only as a method group (ldftn), never called directly.
    internal static Func<string, ManagedIdentityId> UserAssignedByDelegate() => ManagedIdentityId.FromUserAssignedClientId;

    // Registers a connection-string Table client through the SDK's client-factory extension.
    internal static IAzureClientBuilder<TableServiceClient, TableClientOptions> RegistersAConnectionStringClient<TBuilder>(
        TBuilder builder, string connectionString)
        where TBuilder : IAzureClientFactoryBuilder =>
        builder.AddTableServiceClient(connectionString);

    internal static ManagedIdentityCredential UnusedSystemAssignedGetter()
    {
        _ = ManagedIdentityId.SystemAssigned;
        return new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(FixtureClientId));
    }

    internal static ManagedIdentityCredential ChoosesBetweenIdentities(ManagedIdentityId other, bool useSystemAssigned) =>
        new(useSystemAssigned ? ManagedIdentityId.SystemAssigned : other);

    internal static ManagedIdentityCredential ClientIdOverload() =>
        new(FixtureClientId);

    internal static TableServiceClient DiscardsTheResolvedCredential(IServiceProvider services, TokenCredential other)
    {
        _ = services.GetRequiredService<TableStorageCredential>();
        return new TableServiceClient(new Uri(FixtureEndpoint), other);
    }

    internal static TableServiceClient ChoosesBetweenCredentials(IServiceProvider services, TokenCredential other, bool useOther) =>
        new(new Uri(FixtureEndpoint),
            useOther ? other : services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient UsesTheResolvedCredential(IServiceProvider services) =>
        new(new Uri(FixtureEndpoint), services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient ResolvesFromANonDiHelper(IServiceProvider services) =>
        new(new Uri(FixtureEndpoint), NonDiResolver.GetRequiredService<TableStorageCredential>(services));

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

    // Takes the right factory's address, but hands another factory over. GC.KeepAlive keeps the unused
    // delegate in the IL; the compiler drops a discarded one.
    internal static KeepsTheFactory HandsOverAnotherFactory()
    {
        GC.KeepAlive(new Func<TokenCredential>(Compliant));
        return new(new Func<TokenCredential>(OtherFactory));
    }

    internal static KeepsTheFactory HandsOverACachedDelegate() => new(Compliant);

    internal static KeepsTheFactory HandsOverASameNamedFactory() => new(new Func<TokenCredential>(Impostor.Compliant));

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

    // Hands its identity factory over once, then hands the same factory out from a second method and
    // from a nested method that shares the first one's simple name.
    internal static class ReferencesTheFactoryTwice
    {
        internal static KeepsTheFactory Create() => new(new Func<TokenCredential>(CreateIdentity));

        internal static Func<TokenCredential> AlsoHandsItOut() => new Func<TokenCredential>(CreateIdentity);

        internal static TokenCredential CreateIdentity() => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);

        // Only the exact signature tells this Create from the outer one; the shadowing is the point.
        internal static class Nested
        {
#pragma warning disable S3218
            internal static Func<TokenCredential> Create() => new Func<TokenCredential>(CreateIdentity);
#pragma warning restore S3218
        }
    }

    // Calls ReferencesTheFactoryTwice's identity factory from a different type, which a scan limited to
    // that type and its nested types would miss.
    internal static class CallsTheFactoryFromAnotherType
    {
        internal static TokenCredential CreateEagerly() => ReferencesTheFactoryTwice.CreateIdentity();
    }

    // Declares a factory with the same name and signature as the expected one on another type, so only
    // the declaring type tells them apart; the shadowing is the point.
    internal static class Impostor
    {
#pragma warning disable S3218
        internal static ManagedIdentityCredential Compliant() => throw new NotSupportedException();
#pragma warning restore S3218
    }

    // Deferring wrappers: KeepsTheFactory is the compliant control.
    internal sealed class KeepsTheFactory
    {
        private readonly Lazy<TokenCredential> inner;

        internal KeepsTheFactory(Func<TokenCredential> createInner) =>
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);

        internal TokenCredential Inner => inner.Value;
    }

    // Stores a factory loaded from a field (a simple load, like the parameter) instead of its parameter.
    internal sealed class SubstitutesTheFactory
    {
        private static readonly Func<TokenCredential> Substitute = OtherFactory;
        private readonly Lazy<TokenCredential> inner;

        internal SubstitutesTheFactory(Func<TokenCredential> createInner)
        {
            ArgumentNullException.ThrowIfNull(createInner);
            inner = new Lazy<TokenCredential>(Substitute, LazyThreadSafetyMode.PublicationOnly);
        }

        internal TokenCredential Inner => inner.Value;
    }

    // Loads its parameter for the Lazy, but only after overwriting it.
    internal sealed class ReassignsTheFactory
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReassignsTheFactory(Func<TokenCredential> createInner)
        {
            ArgumentNullException.ThrowIfNull(createInner);
            createInner = OtherFactory;
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);
        }

        internal TokenCredential Inner => inner.Value;
    }

    // Lets another method overwrite its parameter through a reference before loading it for the Lazy.
    internal sealed class ReplacesTheFactoryByReference
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReplacesTheFactoryByReference(Func<TokenCredential> createInner)
        {
            Replace(ref createInner);
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);
        }

        internal TokenCredential Inner => inner.Value;

        private static void Replace(ref Func<TokenCredential> factory) => factory = OtherFactory;
    }

    // Keeps the handed-over factory, but a second constructor accepts any ready-made credential.
    internal sealed class AlsoAcceptsACredential
    {
        private readonly Lazy<TokenCredential> inner;

        internal AlsoAcceptsACredential(Func<TokenCredential> createInner) =>
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);

        internal AlsoAcceptsACredential(TokenCredential credential) =>
            inner = new Lazy<TokenCredential>(credential);

        internal TokenCredential Inner => inner.Value;
    }

    // Keeps the handed-over factory, but its Lazy field isn't readonly, so the Lazy could be replaced
    // after construction; the writable field is the point.
    internal sealed class KeepsAWritableLazy
    {
#pragma warning disable S2933
        private Lazy<TokenCredential> inner;
#pragma warning restore S2933

        internal KeepsAWritableLazy(Func<TokenCredential> createInner) =>
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);

        internal TokenCredential Inner => inner.Value;
    }

    // Keeps the handed-over factory in a readonly field, but a method later replaces the Lazy
    // through a reference to that field.
    internal sealed class ReplacesTheLazyLater
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReplacesTheLazyLater(Func<TokenCredential> createInner) =>
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);

        internal TokenCredential Inner => inner.Value;

        internal void Replace() =>
            Unsafe.AsRef(in inner) = new Lazy<TokenCredential>(OtherFactory, LazyThreadSafetyMode.PublicationOnly);
    }

    // Keeps the handed-over factory in a readonly field, but a type nested two levels inside it later
    // replaces the Lazy through a reference to that field.
    internal sealed class ReplacesTheLazyFromANestedType
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReplacesTheLazyFromANestedType(Func<TokenCredential> createInner) =>
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);

        internal TokenCredential Inner => inner.Value;

        internal static class Outer
        {
            internal static class Swapper
            {
                internal static void Replace(ReplacesTheLazyFromANestedType wrapper) =>
                    Unsafe.AsRef(in wrapper.inner) = new Lazy<TokenCredential>(OtherFactory, LazyThreadSafetyMode.PublicationOnly);
            }
        }
    }

    // Keeps the handed-over factory but creates the inner credential while being constructed.
    internal sealed class ReadsTheFactoryEagerly
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReadsTheFactoryEagerly(Func<TokenCredential> createInner)
        {
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);
            _ = inner.Value;
        }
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

    // Its overrides read the Lazy (the async one through its state machine), and so does a
    // same-named private overload that the constructor calls eagerly.
    internal sealed class ReadsThroughASameNamedOverload : TokenCredential
    {
        private readonly Lazy<TokenCredential> inner;

        internal ReadsThroughASameNamedOverload(Func<TokenCredential> createInner)
        {
            inner = new Lazy<TokenCredential>(createInner, LazyThreadSafetyMode.PublicationOnly);
            _ = GetToken();
        }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            inner.Value.GetToken(requestContext, cancellationToken);

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            await inner.Value.GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);

        private TokenCredential GetToken() => inner.Value;
    }

    internal sealed class DerivedUserAssignedIdentity()
        : ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(FixtureClientId));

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
        : TableServiceClient(endpoint, new TableSharedKeyCredential(FixtureAccount, FixtureKey));

    // Same name and generic shape as Microsoft DI's extension, but not DI: the rule must reject it.
    internal static class NonDiResolver
    {
        internal static T GetRequiredService<T>(IServiceProvider services)
            where T : class =>
            (T)services.GetService(typeof(object))!;
    }
}
