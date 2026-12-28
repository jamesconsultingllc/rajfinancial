using System.Reflection;
using System.Text.Json.Serialization;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// Protected asset values (account or policy number, routing number, EIN, VIN).
// ----------------------------------------------------------------------------
// A full value may exist in two places only: the change a request carries, and
// the ProtectedValues column. Responses hold a masked form, and metadata, which
// is stored and returned as plain JSON, holds none of them.
// ============================================================================
public class AssetSensitiveDataInvariantsTests
{
    private static readonly string[] ProtectedNames =
        ["AccountNumber", "PolicyNumber", "RoutingNumber", "Ein", "Vin", "ProtectedValues"];

    [Theory]
    [InlineData(typeof(AssetDto))]
    [InlineData(typeof(AssetDetailDto))]
    [InlineData(typeof(AssetPageDto))]
    [InlineData(typeof(PortfolioSummaryDto))]
    public void Responses_ShouldCarryProtectedValuesOnlyInMaskedForm(Type response)
    {
        var offenders = Graph(response)
            .SelectMany(type => Properties(type).Select(property => (Type: type, Property: property)))
            .Where(entry => IsProtected(entry.Property.Name) && entry.Property.PropertyType != typeof(SensitiveValueDto))
            .Select(entry => $"{entry.Type.Name}.{entry.Property.Name}");

        offenders.Should().BeEmpty("a response shows a protected value only as a SensitiveValueDto");
    }

    [Theory]
    [InlineData(typeof(AssetDto))]
    [InlineData(typeof(AssetDetailDto))]
    [InlineData(typeof(AssetPageDto))]
    [InlineData(typeof(PortfolioSummaryDto))]
    public void Responses_ShouldNotReferToTheChangeTypes(Type response) =>
        Graph(response).Should().NotContain([typeof(SensitiveFieldChange), typeof(AssetSensitiveChanges)]);

    [Theory]
    [InlineData(typeof(DisposeAssetRequest))]
    [InlineData(typeof(PortfolioSummaryDto))]
    public void ContractsWithoutProtectedValues_ShouldDeclareNone(Type contract) =>
        Graph(contract).SelectMany(Properties).Select(property => property.Name)
            .Where(name => IsProtected(name) || name.EndsWith("Sensitive", StringComparison.Ordinal))
            .Should().BeEmpty();

    [Fact]
    public void MaskedValue_ShouldHaveOnlyTheFlagAndTheMask() =>
        Properties(typeof(SensitiveValueDto)).Select(p => p.Name).Should().BeEquivalentTo("HasValue", "Masked");

    [Fact]
    public void Metadata_ShouldNotDeclareAProtectedValue()
    {
        var types = Graph(typeof(IAssetMetadata));
        types.Count.Should().BeGreaterThan(Enum.GetValues<AssetType>().Length, "nested records are part of the scan");

        types.SelectMany(type => Properties(type).Where(p => IsProtected(p.Name)).Select(p => $"{type.Name}.{p.Name}"))
            .Should().BeEmpty("metadata is stored as plain JSON");
    }

    [Fact]
    public void Metadata_ShouldRejectUnknownJsonMembers()
    {
        Graph(typeof(IAssetMetadata))
            .Where(type => type.IsClass
                && type.GetCustomAttribute<JsonUnmappedMemberHandlingAttribute>()?.UnmappedMemberHandling
                    != JsonUnmappedMemberHandling.Disallow)
            .Select(type => type.Name)
            .Should().BeEmpty("a protected value sent inside metadata must be refused, not ignored");
    }

    [Fact]
    public void ListRow_ShouldNotCarryTheProtectedValues() =>
        Properties(typeof(AssetSummaryRow)).Select(p => p.Name)
            .Should().NotContain([nameof(Asset.ProtectedValues), nameof(Asset.LegacyAccountNumber)]);

    private static bool IsProtected(string name) =>
        ProtectedNames.Any(protectedName => name.EndsWith(protectedName, StringComparison.Ordinal));

    private static PropertyInfo[] Properties(Type type) => type.GetProperties(BindingFlags.Instance | BindingFlags.Public);

    /// <summary>The asset contract types reachable from <paramref name="root"/>, through lists and unions.</summary>
    private static HashSet<Type> Graph(Type root)
    {
        var seen = new HashSet<Type>();
        var pending = new Stack<Type>([root]);
        while (pending.TryPop(out var type))
        {
            if (type.Namespace?.StartsWith(typeof(AssetDto).Namespace!, StringComparison.Ordinal) != true
                || type.IsEnum || !seen.Add(type))
                continue;

            foreach (var next in Properties(type).SelectMany(property => Unwrap(property.PropertyType))
                         .Concat(type.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => a.DerivedType)))
                pending.Push(next);
        }

        return seen;
    }

    private static IEnumerable<Type> Unwrap(Type type)
    {
        if (type.IsArray)
            return [type.GetElementType()!];

        return type.IsGenericType ? type.GetGenericArguments() : [type];
    }
}
