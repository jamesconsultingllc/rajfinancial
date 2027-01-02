using System.Diagnostics.CodeAnalysis;
using Azure.Data.Tables;
using Microsoft.Extensions.DependencyInjection;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
///     Builds a Table Storage store whose client, table provisioning policy and table name are always explicit
///     constructor arguments (AB#674); its other constructor parameters come from DI.
/// </summary>
/// <remarks>
///     <see cref="ActivatorUtilities.CreateInstance{T}(IServiceProvider, object[])" /> resolves an omitted optional
///     constructor parameter from DI before using its default, so a <see cref="string" /> registered in DI would become
///     an omitted table name. A factory created for these three argument types takes the table name, a
///     <see langword="null" /> one included, from its arguments only.
/// </remarks>
internal static class TableStoreActivator
{
    private static readonly Type[] ArgumentTypes = [typeof(TableServiceClient), typeof(TableProvisioning), typeof(string)];

    /// <summary>Creates <typeparamref name="TStore" /> with the given client, provisioning policy and table name.</summary>
    /// <typeparam name="TStore">The store type; its constructor takes these three arguments and services from DI.</typeparam>
    /// <param name="services">Resolves the store's other constructor parameters.</param>
    /// <param name="client">The store's table service client.</param>
    /// <param name="provisioning">Whether the store may create its table.</param>
    /// <param name="tableName">
    ///     The table name the store keeps, or <see langword="null" /> for a store that reads it from its options at first
    ///     use.
    /// </param>
    /// <returns>The store.</returns>
    public static TStore Create<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>(
        IServiceProvider services, TableServiceClient client, TableProvisioning provisioning, string? tableName) =>
        ActivatorUtilities.CreateFactory<TStore>(ArgumentTypes)(services, [client, provisioning, tableName]);
}
