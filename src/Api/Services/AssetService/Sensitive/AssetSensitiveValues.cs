using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     Applies changes to the protected values of an asset. It is the only writer of
///     <see cref="Asset.ProtectedValues"/> and <see cref="Asset.ProtectedValueSuffixes"/> and keeps
///     the two in step.
/// </summary>
public sealed class AssetSensitiveValues(ISensitiveValueProtector protector)
{
    private const int EIN_DIGITS = 9;
    private const int EIN_PREFIX_LENGTH = 2;

    /// <summary>
    ///     Applies validated changes. A field that is left out or marked keep is not touched, and when
    ///     nothing changes the stored form is not read or rewritten.
    /// </summary>
    public void Apply(Asset asset, AssetSensitiveChanges? changes)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (changes is null || !HasChange(changes))
            return;

        var current = asset.ProtectedValues is null
            ? SensitiveValueSet.Empty
            : SensitiveValueSet.FromJson(protector.Unprotect(asset.ProtectedValues));

        var updated = new SensitiveValueSet
        {
            AccountNumber = Next(current.AccountNumber, changes.AccountNumber, value => value.Trim()),
            RoutingNumber = Next(current.RoutingNumber, changes.RoutingNumber, value => value),
            Ein = Next(current.Ein, changes.Ein, NormalizeEin),
            Vin = Next(current.Vin, changes.Vin, value => value.ToUpperInvariant())
        };

        var json = updated.ToJson();
        asset.ProtectedValues = json is null ? null : protector.Protect(json);
        asset.ProtectedValueSuffixes = SensitiveValueMask.ToSuffixes(updated).ToJson();

        // The earlier copy must not outlive a replaced or cleared account number.
        if (IsChange(changes.AccountNumber))
            asset.LegacyAccountNumber = null;
    }

    private static bool HasChange(AssetSensitiveChanges changes) =>
        IsChange(changes.AccountNumber) || IsChange(changes.RoutingNumber)
        || IsChange(changes.Ein) || IsChange(changes.Vin);

    private static bool IsChange(SensitiveFieldChange? change) =>
        change is not null && change.Op != SensitiveFieldOperation.Keep;

    private static string? Next(string? current, SensitiveFieldChange? change, Func<string, string> normalize) =>
        change?.Op switch
        {
            null or SensitiveFieldOperation.Keep => current,
            SensitiveFieldOperation.Replace when !string.IsNullOrWhiteSpace(change.Value) => normalize(change.Value),
            SensitiveFieldOperation.Clear => null,
            _ => throw new InvalidOperationException("A change to a protected value reached the service without validation.")
        };

    internal static string NormalizeEin(string value) =>
        value.Length == EIN_DIGITS ? value.Insert(EIN_PREFIX_LENGTH, "-") : value;
}
