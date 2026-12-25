namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Failure signals of the two Table stores and the Table service as the tests expect them: telemetry
/// reasons, the confirm store's error message and the service's missing-table and missing-permission
/// error codes. Literals on purpose, independent of the production constants.
/// </summary>
internal static class TableStoreFailures
{
    public const string RequestFailedReason = "request_failed";
    public const string CleanupTableInitFailedReason = "cleanup_table_init_failed";
    public const string ConfirmStoreUnavailableMessage = "Confirmation token store unavailable.";

    /// <summary>The Table service's error code for a missing table.</summary>
    public const string TableNotFoundErrorCode = "TableNotFound";

    /// <summary>The Table service's error message for a missing table.</summary>
    public const string TableNotFoundMessage = "The table specified does not exist.";

    /// <summary>The storage service's error code when the caller's role does not grant the data action.</summary>
    public const string AuthorizationPermissionMismatchErrorCode = "AuthorizationPermissionMismatch";
}
