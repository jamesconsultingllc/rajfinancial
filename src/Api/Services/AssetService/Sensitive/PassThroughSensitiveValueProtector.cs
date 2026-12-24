namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     Stores protected asset values as they are. <b>The values are not yet encrypted at rest by the
///     application.</b> Replace this registration when application-level encryption is added.
/// </summary>
internal sealed class PassThroughSensitiveValueProtector : ISensitiveValueProtector
{
    /// <inheritdoc/>
    public string Protect(string values) => values;

    /// <inheritdoc/>
    public string Unprotect(string stored) => stored;
}
