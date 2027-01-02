using System.ComponentModel;

namespace RajFinancial.Shared.Contracts.Storage;

/// <summary>
/// How an API store authenticates to Azure Table Storage. Bound per store, for example
/// <c>RateLimit:StorageAuthentication</c> and <c>Ai:Safety:Confirm:Storage:Authentication</c>.
/// </summary>
/// <remarks>
/// A missing setting binds to <see cref="ConnectionString"/>, so existing deployments and
/// Azurite-based local development keep today's behaviour until a store explicitly opts in.
/// Member names and numeric values are a stored configuration contract (app settings may use
/// either); never rename or renumber them. <see cref="TableStorageAuthenticationConverter"/> binds it
/// without ever echoing an unrecognized value; an explicit blank or malformed value is rejected at
/// startup rather than treated as missing.
/// <para>
/// Configuration only: the converter maps any unrecognized text to an undefined value instead of
/// throwing, which the startup validators reject. Do not use this enum in HTTP routes, queries or
/// DTOs, where that mapping would bypass request validation instead of producing a 400.
/// </para>
/// </remarks>
[TypeConverter(typeof(TableStorageAuthenticationConverter))]
public enum TableStorageAuthentication
{
    /// <summary>
    /// Resolve the store's named connection string (ConnectionStrings, top-level config, or
    /// environment variable). Default; the only mode supported in Development (Azurite).
    /// </summary>
    ConnectionString = 0,

    /// <summary>
    /// Keyless: the Function App's system-assigned managed identity, sent only to the store's
    /// explicit <c>https://&lt;account&gt;.table.core.windows.net/</c> endpoint. Never falls
    /// back to a connection string or another credential. Tables must already exist.
    /// </summary>
    SystemAssignedManagedIdentity = 1,
}
