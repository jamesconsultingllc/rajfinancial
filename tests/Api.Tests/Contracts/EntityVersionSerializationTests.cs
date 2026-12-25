using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Tests.Contracts;

/// <summary>The entity version on the wire.</summary>
public class EntityVersionSerializationTests
{
    private const string VERSION = "00000000000007d1";

    [Fact]
    public void Both_formats_carry_the_version()
    {
        var entity = new EntityDto
        {
            Id = Guid.NewGuid(), Type = EntityType.Business, Name = "Sample", Slug = "sample", IsActive = true,
            CreatedAt = DateTime.UtcNow, Version = VERSION
        };
        var detail = new EntityDetailDto
        {
            Id = entity.Id, Type = entity.Type, Name = entity.Name, Slug = entity.Slug, IsActive = true,
            CreatedAt = entity.CreatedAt, ChildEntityCount = 0, Version = VERSION
        };

        MemoryPackSerializer.Deserialize<EntityDto>(MemoryPackSerializer.Serialize(entity))!.Version.Should().Be(VERSION);
        MemoryPackSerializer.Deserialize<EntityDetailDto>(MemoryPackSerializer.Serialize(detail))!.Version.Should().Be(VERSION);
        JsonSerializer.Serialize(detail, JsonSerializerOptions.Web).Should().Contain($"\"version\":\"{VERSION}\"");
    }
}
