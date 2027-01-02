using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Startup validation shared by every store that supports <see cref="TableStorageAuthentication"/>
/// (rate-limit counters, AI confirm tokens). Messages name configuration keys only and never
/// echo configured values.
/// </summary>
internal static partial class TableStorageAuthenticationRules
{
    /// <summary>Closing sentence of every value-free Table Storage configuration diagnostic.</summary>
    public const string ValueNotShown = "The configured value is not shown.";

    /// <summary>
    /// The Azure table naming rule (3-63 characters, a letter first, then only letters and digits) as a
    /// regular-expression body with no anchors, stated once: the connection-string checks anchor it with
    /// <c>^</c> and <c>$</c> as on develop, the keyless check with <c>^</c> and <c>\z</c>.
    /// </summary>
    public const string TableNamePattern = "[A-Za-z][A-Za-z0-9]{2,62}";

    // Azure reserves this table name; table names are case-insensitive, so no user table can have it in any case.
    private const string RESERVED_TABLE_NAME = "Tables";

    /// <summary>
    /// The rules a keyless table name must follow, completing a diagnostic that starts with the setting's key. The
    /// same fixed text is used for every rejected name, so the configured value is never echoed.
    /// </summary>
    public const string KeylessTableNameRule =
        "must be 3-63 characters, start with a letter, contain only letters and digits, and not be the reserved name " +
        "\"" + RESERVED_TABLE_NAME + "\" in any letter case (Azure table naming rules). " + ValueNotShown;

    /// <summary>
    /// Whether <paramref name="tableName"/> follows the Azure table naming rules (3-63 characters, a letter first,
    /// then only letters and digits, and not the reserved name "Tables" in any case) through its last character. A
    /// keyless store keeps the table name it was given (AB#674), so a final line feed or the reserved name, which the
    /// stores' existing <c>$</c>-anchored checks accept, is rejected for it.
    /// </summary>
    /// <param name="tableName">Configured table name (never echoed).</param>
    /// <returns><see langword="true"/> when the whole name is valid.</returns>
    public static bool IsKeylessTableName(string tableName) =>
        KeylessTableNameRegex().IsMatch(tableName)
        && !string.Equals(tableName, RESERVED_TABLE_NAME, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^" + TableNamePattern + @"\z")]
    private static partial Regex KeylessTableNameRegex();

    /// <summary>
    /// Appends a failure when the mode is undefined; when the keyless mode is used in Development,
    /// while the workload-identity token-file variable was set at the host's startup validation
    /// (<see cref="TableStorageTokenExchangeStartupCheck"/>) or without a valid endpoint; or when an
    /// endpoint is set on the connection-string path (a half-applied switch).
    /// </summary>
    /// <param name="authentication">Configured mode.</param>
    /// <param name="tableServiceUri">Configured endpoint (never echoed).</param>
    /// <param name="authenticationKey">Configuration key of the mode, for messages.</param>
    /// <param name="tableServiceUriKey">Configuration key of the endpoint, for messages.</param>
    /// <param name="environment">Host environment; the keyless mode is rejected in Development.</param>
    /// <param name="tokenExchange">
    /// The calling validator's own startup read of the token-file variable; later validations, such as
    /// configuration reloads, reuse it.
    /// </param>
    /// <param name="failures">Failure list to append to.</param>
    public static void Validate(
        TableStorageAuthentication authentication,
        string? tableServiceUri,
        string authenticationKey,
        string tableServiceUriKey,
        IHostEnvironment environment,
        TableStorageTokenExchangeStartupCheck tokenExchange,
        List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(tokenExchange);
        ArgumentNullException.ThrowIfNull(failures);

        switch (authentication)
        {
            case TableStorageAuthentication.ConnectionString:
                // Only null or empty is unset; a white-space-only value is an incomplete setting.
                if (!string.IsNullOrEmpty(tableServiceUri))
                {
                    failures.Add(
                        $"{tableServiceUriKey} must not be set unless {authenticationKey}=" +
                        $"{nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} (prevents a half-applied switch). " +
                        ValueNotShown);
                }
                break;

            case TableStorageAuthentication.SystemAssignedManagedIdentity:
                // Local hosts have no system-assigned identity, and this path accepts only
                // public-cloud endpoints, so Azurite is unsupported; rejecting here also stops a
                // developer process on an Azure VM from reaching a cloud table with that VM's
                // identity. Hosted Function Apps run as Production unless
                // AZURE_FUNCTIONS_ENVIRONMENT says otherwise.
                if (environment.IsDevelopment())
                {
                    failures.Add(
                        $"{authenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} " +
                        $"is not supported in Development; use {nameof(TableStorageAuthentication.ConnectionString)} (Azurite) locally.");
                }

                // Azure.Core can exchange a workload-identity token instead of using the
                // system-assigned identity. This uses the validator's startup read; TableStorageCredential
                // checks on every token request, so a variable that appears later is refused there.
                if (tokenExchange.WasTokenExchangeConfigured)
                {
                    failures.Add(
                        $"{authenticationKey}={nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} " +
                        $"is not supported while {TableStorageTokenExchangeGuard.FederatedTokenFileVariable} is set; " +
                        "the identity client can exchange a workload-identity token instead of using the " +
                        $"system-assigned identity. Unset {TableStorageTokenExchangeGuard.FederatedTokenFileVariable} " +
                        $"for this host, or set {authenticationKey}={nameof(TableStorageAuthentication.ConnectionString)}, " +
                        $"configure that store's connection name and connection string, and remove {tableServiceUriKey}. " +
                        ValueNotShown);
                }

                if (!TableStorageEndpointRules.TryNormalize(tableServiceUri, out _))
                    failures.Add($"{tableServiceUriKey} {TableStorageEndpointRules.InvalidEndpointMessage}");
                break;

            default:
                failures.Add(
                    $"{authenticationKey} is not a defined value. Use " +
                    $"{nameof(TableStorageAuthentication.ConnectionString)} or " +
                    $"{nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)}. {ValueNotShown}");
                break;
        }
    }
}
