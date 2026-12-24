namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     <b>Does not encrypt.</b> It returns protected asset values unchanged, so the application stores
///     them unencrypted. It is registered in one place, <c>ApplicationServicesRegistration</c>; replace
///     that registration when application-level encryption is added.
/// </summary>
internal sealed class UnencryptedSensitiveValueProtector : ISensitiveValueProtector
{
    /// <inheritdoc/>
    public string Protect(string values) => values;

    /// <inheritdoc/>
    public string Unprotect(string stored) => stored;
}
