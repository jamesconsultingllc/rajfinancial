using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Services.AssetService;

/// <summary>
///     The asset types a list is limited to. The order they were asked for in and repeats make no
///     difference: two filters of the same types are equal. An empty filter allows every type.
/// </summary>
public sealed class AssetTypeFilter : IEquatable<AssetTypeFilter>
{
    private readonly AssetType[] types;

    private AssetTypeFilter(AssetType[] types) => this.types = types;

    /// <summary>Every type.</summary>
    public static AssetTypeFilter All { get; } = new([]);

    /// <summary>The types to keep, none twice, in the order of <see cref="AssetType"/>.</summary>
    public IReadOnlyList<AssetType> Types => types;

    public bool IsAll => types.Length == 0;

    public static AssetTypeFilter Of(params IEnumerable<AssetType> types) => new([.. types.Distinct().Order()]);

    public bool Equals(AssetTypeFilter? other) => other is not null && types.AsSpan().SequenceEqual(other.types);

    public override bool Equals(object? obj) => Equals(obj as AssetTypeFilter);

    public override int GetHashCode() => types.Aggregate(0, HashCode.Combine);

    /// <summary>The names of the types, separated by commas.</summary>
    public override string ToString() => string.Join(',', types);
}
