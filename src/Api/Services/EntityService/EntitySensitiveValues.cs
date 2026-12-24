using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Services.EntityService;

/// <summary>
///     Applies the protected values a request changes to an entity, and masks them for responses.
/// </summary>
public sealed class EntitySensitiveValues(ISensitiveValueProtector protector)
{
    private const string EIN_FIELD = "Sensitive.Ein";
    private const string EIN_NOT_APPLICABLE = "An EIN can be stored for a business or a trust only";

    /// <summary>Changes what the request replaces or clears and keeps everything else.</summary>
    public void Apply(Entity entity, EntitySensitiveChanges? changes)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var change = changes?.Ein;
        if (change is null || change.Op == SensitiveFieldOperation.Keep)
            return;

        if (change.Op == SensitiveFieldOperation.Replace
            && entity.Type is not (EntityType.Business or EntityType.Trust))
        {
            throw new ValidationException(EIN_NOT_APPLICABLE, new Dictionary<string, object>
            {
                [EIN_FIELD] = new List<string> { EIN_NOT_APPLICABLE }
            });
        }

        var current = entity.ProtectedValues is null
            ? SensitiveValueSet.Empty
            : SensitiveValueSet.FromJson(protector.Unprotect(entity.ProtectedValues));

        var updated = current with
        {
            Ein = change.Op switch
            {
                SensitiveFieldOperation.Replace when !string.IsNullOrWhiteSpace(change.Value) =>
                    AssetSensitiveValues.NormalizeEin(change.Value),
                SensitiveFieldOperation.Clear => null,
                _ => throw new InvalidOperationException(
                    "A change to a protected value reached the service without validation.")
            }
        };

        var json = updated.ToJson();
        entity.ProtectedValues = json is null ? null : protector.Protect(json);
        entity.ProtectedValueSuffixes = SensitiveValueMask.ToSuffixes(updated).ToJson();
    }

    internal static EntitySensitiveDto ToDto(string? suffixesJson) =>
        new() { Ein = SensitiveValueMask.ToDto(suffixesJson).Ein };
}
