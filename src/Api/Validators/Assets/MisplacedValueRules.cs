using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Validators.Assets;

/// <summary>
///     Refuses protected values sent beside the <c>sensitive</c> block instead of inside it. Other
///     unknown members are ignored, so a client can send back a response as an update.
/// </summary>
internal static class MisplacedValueRules
{
    private const string POLICY_NUMBER = "PolicyNumber";

    private static readonly Dictionary<string, (string Field, string Advice)> ProtectedMembers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(AssetSensitiveChanges.AccountNumber)] =
                (nameof(AssetSensitiveChanges.AccountNumber), ProtectedValueDetector.UseAccountNumber),
            [POLICY_NUMBER] = (POLICY_NUMBER, ProtectedValueDetector.UseAccountNumber),
            [nameof(AssetSensitiveChanges.RoutingNumber)] =
                (nameof(AssetSensitiveChanges.RoutingNumber), ProtectedValueDetector.UseRoutingNumber),
            [nameof(AssetSensitiveChanges.Ein)] = (nameof(AssetSensitiveChanges.Ein), ProtectedValueDetector.UseEin),
            [nameof(AssetSensitiveChanges.Vin)] = (nameof(AssetSensitiveChanges.Vin), ProtectedValueDetector.UseVin)
        };

    /// <summary>Refuses members named after a protected value and says where the value belongs.</summary>
    public static void NoMisplacedProtectedValue<T>(this IRuleBuilder<T, Dictionary<string, JsonElement>?> rule) =>
        rule.Custom((members, context) =>
        {
            var misplaced = (members?.Keys ?? Enumerable.Empty<string>()).Where(ProtectedMembers.ContainsKey);
            foreach (var (field, advice) in misplaced.Select(name => ProtectedMembers[name]))
            {
                context.AddFailure(new ValidationFailure(field, advice)
                {
                    ErrorCode = AssetErrorCodes.SensitiveValueMisplaced
                });
            }
        });
}
