using AwesomeAssertions;
using RajFinancial.Api.Tests.Features.Storage;

namespace RajFinancial.Api.Tests.Features;

/// <summary>
/// The in-process BDD exception relies on <c>reqnroll.json</c> mapping the <c>@nonparallel</c> tag to a
/// collection with parallelization disabled. Without it a feature that changes process-wide state would run
/// alongside other tests and still pass itself, so this checks the generated mapping, not the scenarios.
/// </summary>
public sealed class NonParallelFeatureCollectionTests
{
    private const string CATEGORY_TRAIT = "Category";
    private const string NON_PARALLEL_TAG = "nonparallel";

    [Fact]
    public void Every_nonparallel_feature_runs_in_a_collection_with_parallelization_disabled()
    {
        var types = typeof(NonParallelFeatureCollectionTests).Assembly.GetTypes();
        var serialCollections = types
            .SelectMany(type => type.GetCustomAttributesData())
            .Where(attribute => attribute.AttributeType == typeof(CollectionDefinitionAttribute)
                && attribute.NamedArguments.Any(argument =>
                    argument.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization)
                    && argument.TypedValue.Value is true))
            .Select(attribute => (string?)attribute.ConstructorArguments[0].Value)
            .ToHashSet();
        var nonParallelFeatures = types.Where(IsTaggedNonParallel).ToList();

        nonParallelFeatures.Should().Contain(typeof(KeylessTableStorageAuthenticationFeature),
            "the keyless Table Storage feature changes a process-wide variable");
        nonParallelFeatures.Should().OnlyContain(feature => serialCollections.Contains(CollectionOf(feature)),
            "a @nonparallel feature must run in a collection with parallelization disabled");
    }

    private static bool IsTaggedNonParallel(Type type) =>
        type.GetCustomAttributesData()
            .Concat(type.GetMethods().SelectMany(method => method.GetCustomAttributesData()))
            .Any(attribute => attribute.AttributeType == typeof(TraitAttribute)
                && attribute.ConstructorArguments is [{ Value: CATEGORY_TRAIT }, { Value: NON_PARALLEL_TAG }]);

    private static string? CollectionOf(Type type) =>
        type.GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType == typeof(CollectionAttribute))
            .Select(attribute => (string?)attribute.ConstructorArguments[0].Value)
            .SingleOrDefault();
}
