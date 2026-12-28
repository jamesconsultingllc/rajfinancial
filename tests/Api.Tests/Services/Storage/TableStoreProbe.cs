using System.Reflection;
using Azure.Data.Tables;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Reads the client, create-table policy and table name a Table Storage store was built with, and the table client
/// it cached at first use, so tests can check what DI handed the store without sending requests. Each is matched as
/// the store's only field of that type, so a rename does not silently skip the check.
/// </summary>
internal static class TableStoreProbe
{
    /// <summary>Why the connection-string path keeps <see cref="TableProvisioning.CreateIfMissing"/>.</summary>
    public const string LegacyCreatesMissingTable = "the legacy path still creates a missing table, as on a fresh Azurite instance";

    /// <summary>Why the connection-string path is given no table name.</summary>
    public const string LegacyReadsTableNameAtFirstUse = "the legacy path still reads the current table name at first use";

    /// <summary>The <see cref="TableProvisioning"/> the store was constructed with.</summary>
    public static TableProvisioning ProvisioningOf(object store) => SingleField<TableProvisioning>(store);

    /// <summary>The <see cref="TableServiceClient"/> the store was constructed with.</summary>
    public static TableServiceClient ClientOf(object store) => SingleField<TableServiceClient>(store);

    /// <summary>
    /// The <see cref="TableClient"/> the store cached at first use, naming the account and table its requests go
    /// to, or null before first use.
    /// </summary>
    public static TableClient? TableOf(object store) => SingleField<TableClient?>(store);

    /// <summary>
    /// The table name the store was given with its client: set on the keyless path, null on the connection-string
    /// path, which reads the current name at first use.
    /// </summary>
    public static string? BoundTableNameOf(object store) => SingleField<string?>(store);

    private static T SingleField<T>(object store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var fields = store.GetType()
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.FieldType == typeof(T))
            .ToList();
        if (fields is not [var field])
            throw new InvalidOperationException($"{store.GetType().Name} must have exactly one {typeof(T).Name} field.");

        return (T)field.GetValue(store)!;
    }
}
