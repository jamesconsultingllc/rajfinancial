namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Detects the workload-identity token-exchange setting that would silently change which identity the
/// keyless Table Storage path uses (AB#674). Azure.Core's <c>ManagedIdentityCredential</c> for the
/// system-assigned identity switches to a workload-identity token exchange when
/// <c>AZURE_FEDERATED_TOKEN_FILE</c>, <c>AZURE_TENANT_ID</c> and <c>AZURE_CLIENT_ID</c> are all set, and
/// offers no public opt-out. So the keyless path refuses to run while the token-file variable is set:
/// startup validation rejects the keyless mode when the variable is set as the host starts
/// (<see cref="TableStorageTokenExchangeStartupCheck"/>, used by <see cref="TableStorageAuthenticationRules"/>), and
/// <see cref="TableStorageCredential"/> refuses every token request while it is set (a token the Tables client already
/// holds may be reused, at most until it expires, since the refusal applies only when the Tables client asks for a new
/// token; and <see cref="TableStorageCredential"/>'s check is not atomic with the SDK's read: a request whose identity
/// client sees the variable in between may still obtain a workload-identity token, which may be reused the same way;
/// each request has its own identity client, so the exchange ends with that request).
/// </summary>
/// <remarks>
/// Reads the process environment, the same source the SDK reads. Only whether the variable is set is
/// used; its value never reaches a message, log or exception. Any non-empty value counts, white space
/// included, and the other two variables are not consulted, which is stricter than the SDK. This is the
/// only environment-variable read the architecture tests allow in the Table Storage code outside the two
/// legacy connection-string factories.
/// </remarks>
internal static class TableStorageTokenExchangeGuard
{
    /// <summary>
    /// The environment variable whose presence makes the keyless path refuse. The SDK starts its token exchange only
    /// when this variable and the tenant and client variables are all set; the application refuses on this one alone.
    /// </summary>
    public const string FederatedTokenFileVariable = "AZURE_FEDERATED_TOKEN_FILE";

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="FederatedTokenFileVariable"/> has any non-empty value
    /// in this process.
    /// </summary>
    public static bool IsTokenExchangeConfigured() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(FederatedTokenFileVariable));
}
