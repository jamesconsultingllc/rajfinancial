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

        Store(entity, Read(entity) with
        {
            Ein = change.Op switch
            {
                SensitiveFieldOperation.Replace when !string.IsNullOrWhiteSpace(change.Value) =>
                    AssetSensitiveValues.NormalizeEin(change.Value),
                SensitiveFieldOperation.Clear => null,
                _ => throw new InvalidOperationException(
                    "A change to a protected value reached the service without validation.")
            }
        });

        // The earlier copy must not outlive a replaced or cleared EIN.
        if (entity.Business is not null)
            entity.Business.LegacyEin = null;
        if (entity.Trust is not null)
            entity.Trust.LegacyEin = null;
    }

    /// <summary>
    ///     Protects an EIN that an earlier API version left in the metadata, before that metadata is
    ///     replaced. An entity that already has a protected EIN keeps it.
    /// </summary>
    /// <returns>
    ///     The EIN that the new metadata must carry because it differs from the protected one, so that
    ///     <c>copy-late-entity-eins.sql</c> still lists the entity; otherwise <c>null</c>.
    /// </returns>
    public string? MoveLegacyEin(Entity entity, string? legacyEin)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (string.IsNullOrWhiteSpace(legacyEin))
            return null;

        var current = Read(entity);
        if (current.Ein is not null)
            return string.Equals(current.Ein, legacyEin, StringComparison.Ordinal) ? null : legacyEin;

        Store(entity, current with { Ein = legacyEin });
        return null;
    }

    private SensitiveValueSet Read(Entity entity) =>
        entity.ProtectedValues is null
            ? SensitiveValueSet.Empty
            : SensitiveValueSet.FromJson(protector.Unprotect(entity.ProtectedValues));

    private void Store(Entity entity, SensitiveValueSet values)
    {
        var json = values.ToJson();
        entity.ProtectedValues = json is null ? null : protector.Protect(json);
        entity.ProtectedValueSuffixes = SensitiveValueMask.ToSuffixes(values).ToJson();
    }

    internal static EntitySensitiveDto ToDto(string? suffixesJson) =>
        new() { Ein = SensitiveValueMask.ToDto(suffixesJson).Ein };
}
