using System.Reflection;
using System.Text.Json.Serialization;
using MemoryPack;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Contracts.Entities.Business;
using RajFinancial.Shared.Contracts.Entities.Trust;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// An entity's EIN is returned in masked form only. The metadata records keep a
// request-only member under the earlier name so that it can be refused.
// ============================================================================
public class EntitySensitiveDataInvariantsTests
{
    [Theory]
    [InlineData(typeof(EntityDto))]
    [InlineData(typeof(EntityDetailDto))]
    public void Responses_ShouldShowAnEinOnlyInMaskedForm(Type response)
    {
        response.GetProperty("Sensitive")!.PropertyType.Should().Be(typeof(EntitySensitiveDto));
        response.GetProperty("Ein").Should().BeNull();
        typeof(EntitySensitiveDto).GetProperties().Should().OnlyContain(p => p.PropertyType == typeof(SensitiveValueDto));
    }

    [Theory]
    [InlineData(typeof(BusinessEntityMetadata))]
    [InlineData(typeof(TrustEntityMetadata))]
    public void Metadata_ShouldDeclareNoEinBesideTheRefusedMember(Type metadata) =>
        metadata.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.Name.EndsWith("Ein", StringComparison.Ordinal))
            .Select(p => p.Name)
            .Should().Equal("RetiredEin");

    [Theory]
    [InlineData(typeof(BusinessEntityMetadata))]
    [InlineData(typeof(TrustEntityMetadata))]
    public void Metadata_ShouldKeepTheStoredEinOutOfEveryContract(Type metadata)
    {
        var stored = metadata.GetProperty("LegacyEin", BindingFlags.Instance | BindingFlags.NonPublic)!;

        stored.GetMethod!.IsAssembly.Should().BeTrue();
        stored.SetMethod!.IsAssembly.Should().BeTrue();
        stored.IsDefined(typeof(JsonIgnoreAttribute)).Should().BeTrue();
        stored.IsDefined(typeof(MemoryPackIgnoreAttribute)).Should().BeTrue();
    }
}
