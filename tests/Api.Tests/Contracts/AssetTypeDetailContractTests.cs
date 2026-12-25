using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using MemoryPack;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Contracts;

/// <summary>
///     The wire contract of asset metadata and protected values in JSON and MemoryPack.
/// </summary>
public sealed class AssetTypeDetailContractTests
{
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static TheoryData<AssetType> Types => AssetTypeSamples.Types;

    [Theory]
    [MemberData(nameof(Types))]
    public void Metadata_round_trips_through_json_with_the_asset_type_name(AssetType type)
    {
        var original = AssetTypeSamples.All[type];

        var json = JsonSerializer.Serialize(original, WireOptions);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("type").GetString().Should().Be(type.ToString());
        var result = JsonSerializer.Deserialize<IAssetMetadata>(json, WireOptions);
        result.Should().BeOfType(original.GetType());
        result.Should().BeEquivalentTo(original, options => options.PreferringRuntimeMemberTypes());
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Metadata_round_trips_through_memorypack_inside_a_request(AssetType type)
    {
        var original = new CreateAssetRequest
        {
            Name = "Sample", Type = type, CurrentValue = 1, Metadata = AssetTypeSamples.All[type]
        };

        var result = MemoryPackSerializer.Deserialize<CreateAssetRequest>(MemoryPackSerializer.Serialize(original));

        result!.Metadata.Should().BeOfType(original.Metadata.GetType());
        result.Should().BeEquivalentTo(original, options => options.PreferringRuntimeMemberTypes());
    }

    [Fact]
    public void Every_asset_type_has_one_json_discriminator_and_one_memorypack_tag()
    {
        var json = typeof(IAssetMetadata).GetCustomAttributes<JsonDerivedTypeAttribute>().ToList();
        var memoryPack = typeof(IAssetMetadata).GetCustomAttributes<MemoryPackUnionAttribute>().ToList();

        json.Select(a => a.TypeDiscriminator).Should().BeEquivalentTo(Enum.GetNames<AssetType>());
        memoryPack.Select(a => a.Type).Should().BeEquivalentTo(json.Select(a => a.DerivedType));
        json.Select(a => a.DerivedType).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(AssetType.Vehicle, "vin")]
    [InlineData(AssetType.BankAccount, "routingNumber")]
    [InlineData(AssetType.Business, "ein")]
    [InlineData(AssetType.Insurance, "policyNumber")]
    [InlineData(AssetType.Investment, "accountNumber")]
    public void Metadata_rejects_a_protected_value_as_an_unknown_member(AssetType type, string member)
    {
        var json = JsonSerializer.Serialize(AssetTypeSamples.All[type], WireOptions);
        var withMember = json[..^1] + $",\"{member}\":\"TEST\"}}";

        var act = () => JsonSerializer.Deserialize<IAssetMetadata>(withMember, WireOptions);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void Sensitive_operations_use_lower_case_names()
    {
        var changes = new AssetSensitiveChanges
        {
            AccountNumber = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = "TEST-1234" },
            Ein = new SensitiveFieldChange { Op = SensitiveFieldOperation.Clear },
            Vin = new SensitiveFieldChange()
        };

        var json = JsonSerializer.Serialize(changes, WireOptions);

        json.Should().Contain("\"op\":\"replace\"").And.Contain("\"op\":\"clear\"").And.Contain("\"op\":\"keep\"");
        JsonSerializer.Deserialize<AssetSensitiveChanges>(json, WireOptions).Should().Be(changes);
        MemoryPackSerializer.Deserialize<AssetSensitiveChanges>(MemoryPackSerializer.Serialize(changes)).Should().Be(changes);
    }

    [Fact]
    public void Masked_response_sent_back_as_a_request_keeps_every_value()
    {
        var response = new AssetSensitiveDto { AccountNumber = new SensitiveValueDto { HasValue = true, Masked = "••••1234" } };

        var request = JsonSerializer.Deserialize<AssetSensitiveChanges>(
            JsonSerializer.Serialize(response, WireOptions), WireOptions)!;

        request.AccountNumber!.Op.Should().Be(SensitiveFieldOperation.Keep);
        request.AccountNumber.Value.Should().BeNull();
    }

    [Fact]
    public void Sensitive_response_round_trips_through_memorypack()
    {
        var original = new AssetSensitiveDto { Vin = new SensitiveValueDto { HasValue = true, Masked = "•••••••••••123456" } };

        MemoryPackSerializer.Deserialize<AssetSensitiveDto>(MemoryPackSerializer.Serialize(original)).Should().Be(original);
        MemoryPackSerializer.Deserialize<SensitiveValueDto>(MemoryPackSerializer.Serialize(original.Vin)).Should().Be(original.Vin);
    }

    [Fact]
    public void Sensitive_change_does_not_print_its_value()
    {
        var change = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = "TEST-1234" };

        change.ToString().Should().NotContain("1234").And.Contain("Replace");
        new CreateAssetRequest { Name = "Sample", Type = AssetType.Other, CurrentValue = 1, Sensitive = new() { AccountNumber = change } }
            .ToString().Should().NotContain("1234");
    }
}
