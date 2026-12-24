using System.Linq.Expressions;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     Maps <see cref="Asset"/> entities to their DTO representations.
///     Detail mapping folds in computed depreciation values via
///     <see cref="DepreciationCalculator"/>.
/// </summary>
internal static class AssetMapper
{
    /// <summary>
    ///     Selects the columns of a summary. Used in list queries, and in memory for a single asset.
    /// </summary>
    public static readonly Expression<Func<Asset, AssetSummaryRow>> SummaryProjection = asset => new AssetSummaryRow
    {
        Id = asset.Id,
        Name = asset.Name,
        Type = asset.Type,
        CurrentValue = asset.CurrentValue,
        PurchasePrice = asset.PurchasePrice,
        PurchaseDate = asset.PurchaseDate,
        Description = asset.Description,
        Location = asset.Location,
        ProtectedValueSuffixes = asset.ProtectedValueSuffixes,
        InstitutionName = asset.InstitutionName,
        IsDepreciable = asset is DepreciableAsset,
        IsDisposed = asset.IsDisposed,
        CreatedAt = asset.CreatedAt,
        UpdatedAt = asset.UpdatedAt,
        MetadataJson = asset.MetadataJson,
        RowVersion = asset.RowVersion
    };

    private static readonly Func<Asset, AssetSummaryRow> ToSummaryRow = SummaryProjection.Compile();

    /// <summary>
    ///     Maps an <see cref="Asset"/> to its summary <see cref="AssetDto"/>.
    /// </summary>
    public static AssetDto ToDto(this Asset asset) => ToSummaryRow(asset).ToDto();

    /// <summary>
    ///     Maps a summary row to its <see cref="AssetDto"/>.
    /// </summary>
    public static AssetDto ToDto(this AssetSummaryRow asset) => new()
    {
        Id = asset.Id,
        Name = asset.Name,
        Type = asset.Type,
        CurrentValue = asset.CurrentValue.FromMoney(),
        PurchasePrice = asset.PurchasePrice.FromMoney(),
        PurchaseDate = asset.PurchaseDate?.UtcDateTime,
        Description = asset.Description,
        Location = asset.Location,
        Sensitive = SensitiveValueMask.ToDto(asset.ProtectedValueSuffixes),
        InstitutionName = asset.InstitutionName,
        IsDepreciable = asset.IsDepreciable,
        IsDisposed = asset.IsDisposed,
#pragma warning disable S1135 // Placeholder until beneficiary feature lands.
        // TODO: populate when beneficiary feature is implemented
#pragma warning restore S1135
        HasBeneficiaries = false,
        CreatedAt = asset.CreatedAt.UtcDateTime,
        UpdatedAt = asset.UpdatedAt?.UtcDateTime,
        Metadata = AssetMetadataJson.Deserialize(asset.MetadataJson),
        Version = AssetVersion.Format(asset.RowVersion),
    };

    /// <summary>
    ///     Maps an <see cref="Asset"/> to its detailed <see cref="AssetDetailDto"/>,
    ///     including computed depreciation fields for <see cref="DepreciableAsset"/>.
    /// </summary>
    public static AssetDetailDto ToDetailDto(this Asset asset)
    {
        var depreciable = asset as DepreciableAsset;
        var depreciation = depreciable is not null
            ? DepreciationCalculator.Calculate(depreciable)
            : null;

        return new AssetDetailDto
        {
            Id = asset.Id,
            Name = asset.Name,
            Type = asset.Type,
            CurrentValue = asset.CurrentValue.FromMoney(),
            PurchasePrice = asset.PurchasePrice.FromMoney(),
            PurchaseDate = asset.PurchaseDate?.UtcDateTime,
            Description = asset.Description,
            Location = asset.Location,
            Sensitive = SensitiveValueMask.ToDto(asset.ProtectedValueSuffixes),
            InstitutionName = asset.InstitutionName,

            IsDepreciable = depreciable is not null,
            DepreciationMethod = depreciable?.DepreciationMethod,
            SalvageValue = depreciable?.SalvageValue.FromMoney(),
            UsefulLifeMonths = depreciable?.UsefulLifeMonths,
            InServiceDate = depreciable?.InServiceDate?.UtcDateTime,

            AccumulatedDepreciation = depreciation?.AccumulatedDepreciation.FromMoney(),
            BookValue = depreciation?.BookValue.FromMoney(),
            MonthlyDepreciation = depreciation?.MonthlyDepreciation.FromMoney(),
            DepreciationPercentComplete = (double?)depreciation?.DepreciationPercentComplete,

            IsDisposed = asset.IsDisposed,
            DisposalDate = asset.DisposalDate?.UtcDateTime,
            DisposalPrice = asset.DisposalPrice.FromMoney(),
            DisposalNotes = asset.DisposalNotes,

            MarketValue = asset.MarketValue.FromMoney(),
            LastValuationDate = asset.LastValuationDate?.UtcDateTime,

#pragma warning disable S1135 // Placeholder until beneficiary feature lands.
            // TODO: populate when beneficiary feature is implemented
#pragma warning restore S1135
            HasBeneficiaries = false,
            Beneficiaries = [],

            CreatedAt = asset.CreatedAt.UtcDateTime,
            UpdatedAt = asset.UpdatedAt?.UtcDateTime,
            Metadata = AssetMetadataJson.Deserialize(asset.MetadataJson),
            Version = AssetVersion.Format(asset.RowVersion),
        };
    }
}
