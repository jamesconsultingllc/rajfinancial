namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Failure signals of the two Table stores, the keyless credential and the Table service as the tests
/// expect them: telemetry reasons, the confirm store's error message, the sanitized identity failure's
/// error code and message, the token-exchange refusal and its startup failure, and the service's
/// missing-table and missing-permission error codes. Literals on purpose, independent of the production
/// constants.
/// </summary>
internal static class TableStoreFailures
{
    public const string RequestFailedReason = "request_failed";
    public const string CleanupTableInitFailedReason = "cleanup_table_init_failed";
    public const string CleanupBatchFailedReason = "cleanup_batch_failed";
    public const string RetryExhaustedReason = "retry_exhausted";
    public const string ConfirmStoreUnavailableMessage = "Confirmation token store unavailable.";

    /// <summary>The error code of the credential's single sanitized identity failure (AB#674 AC8).</summary>
    public const string TokenUnavailableErrorCode = "TableStorageTokenUnavailable";

    /// <summary>The fixed message of the credential's single sanitized identity failure (AB#674 AC8).</summary>
    public const string TokenUnavailableMessage =
        "Managed-identity token for Azure Table Storage is unavailable. Identity details are omitted; " +
        "check that the Function App's system-assigned identity is enabled and its identity endpoint is reachable.";

    /// <summary>The Table service's error code for a missing table.</summary>
    public const string TableNotFoundErrorCode = "TableNotFound";

    /// <summary>The Table service's error message for a missing table.</summary>
    public const string TableNotFoundMessage = "The table specified does not exist.";

    /// <summary>The storage service's error code when the caller's role does not grant the data action.</summary>
    public const string AuthorizationPermissionMismatchErrorCode = "AuthorizationPermissionMismatch";

    /// <summary>
    /// The environment variable that makes Azure.Core's system-assigned identity client exchange a
    /// workload-identity token instead (AB#674 D2).
    /// </summary>
    public const string FederatedTokenFileVariable = "AZURE_FEDERATED_TOKEN_FILE";

    /// <summary>The error code of the credential's refusal while that variable is set (AB#674 D2).</summary>
    public const string WorkloadIdentityRefusedErrorCode = "TableStorageWorkloadIdentityRefused";

    /// <summary>The fixed message of that refusal; it names the variable, never its value (AB#674 D2).</summary>
    public const string WorkloadIdentityRefusedMessage =
        "Managed-identity token for Azure Table Storage was refused because " + FederatedTokenFileVariable +
        " is set, which can make the identity client exchange a workload-identity token instead of using the " +
        "Function App's system-assigned identity. Unset that variable for this host, or switch the store back to " +
        "connection-string authentication; the variable's value is not shown.";

    /// <summary>The startup failure for a keyless store while that variable is set (AB#674 D2).</summary>
    public static string WorkloadIdentityRejectedAtStartup(string authenticationKey, string tableServiceUriKey) =>
        authenticationKey + "=" + StorageAuthenticationModes.SystemAssignedManagedIdentity +
        " is not supported while " + FederatedTokenFileVariable + " is set; the identity client can exchange a " +
        "workload-identity token instead of using the system-assigned identity. Unset " + FederatedTokenFileVariable +
        " for this host, or set " + authenticationKey + "=" + StorageAuthenticationModes.ConnectionString +
        ", configure that store's connection name and connection string, and remove " + tableServiceUriKey + ". " +
        StorageValidationMessages.ValueNotShown;
}
