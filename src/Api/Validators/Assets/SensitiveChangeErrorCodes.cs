namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     The error codes for a change to a protected value, which each resource has under its own prefix.
/// </summary>
internal sealed record SensitiveChangeErrorCodes(
    string OperationInvalid, string ValueRequired, string ValueUnexpected, string ValueMasked);
