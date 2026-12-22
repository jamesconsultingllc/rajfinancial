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
    internal static TableServiceClient KeylessClientOutsideTheFactory(TokenCredential credential) =>
        new(new Uri("https://examplefake01.table.core.windows.net/"), credential);

    internal static TableServiceClient SharedKeyClient() =>
        new(new Uri("https://examplefake01.table.core.windows.net/"), new TableSharedKeyCredential("examplefake01", "not-a-key"));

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
        return new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId("00000000-0000-0000-0000-000000000000"));
    }

    internal static ManagedIdentityCredential ChoosesBetweenIdentities(ManagedIdentityId other, bool useSystemAssigned) =>
        new(useSystemAssigned ? ManagedIdentityId.SystemAssigned : other);

    internal static ManagedIdentityCredential ClientIdOverload() =>
        new("00000000-0000-0000-0000-000000000000");

    internal static TableServiceClient DiscardsTheResolvedCredential(IServiceProvider services, TokenCredential other)
    {
        _ = services.GetRequiredService<TableStorageCredential>();
        return new TableServiceClient(new Uri("https://examplefake01.table.core.windows.net/"), other);
    }

    internal static TableServiceClient ChoosesBetweenCredentials(IServiceProvider services, TokenCredential other, bool useOther) =>
        new(new Uri("https://examplefake01.table.core.windows.net/"),
            useOther ? other : services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient UsesTheResolvedCredential(IServiceProvider services) =>
        new(new Uri("https://examplefake01.table.core.windows.net/"), services.GetRequiredService<TableStorageCredential>());

    internal static TableServiceClient ResolvesFromANonDiHelper(IServiceProvider services) =>
        new(new Uri("https://examplefake01.table.core.windows.net/"), NonDiResolver.GetRequiredService<TableStorageCredential>(services));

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

    internal static KeepsTheFactory HandsOverAnotherFactory()
    {
        _ = new Func<TokenCredential>(Compliant);
        return new(new Func<TokenCredential>(OtherFactory));
    }

    internal static KeepsTheFactory HandsOverACachedDelegate() => new(Compliant);

    internal static KeepsTheFactory HandsOverASameNamedFactory() => new(new Func<TokenCredential>(Impostor.Compliant));

    private static TokenCredential OtherFactory() => throw new NotSupportedException();

    // Declares a factory with the same name as the expected one on another type; the shadowing is the point.
    private static class Impostor
    {
#pragma warning disable S3218
        internal static TokenCredential Compliant() => throw new NotSupportedException();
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
        : ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId("00000000-0000-0000-0000-000000000000"));

    // Warms the credential up while registering it.
    internal static TokenCredential WarmsUpTheCredential(TokenCredential credential)
    {
        _ = credential.GetToken(new TokenRequestContext([TableStorageCredential.StorageScope]), CancellationToken.None);
        return credential;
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
        : TableServiceClient(endpoint, new TableSharedKeyCredential("examplefake01", "not-a-key"));

    // Same name and generic shape as Microsoft DI's extension, but not DI: the rule must reject it.
    internal static class NonDiResolver
    {
        internal static T GetRequiredService<T>(IServiceProvider services)
            where T : class =>
            (T)services.GetService(typeof(object))!;
    }
}
