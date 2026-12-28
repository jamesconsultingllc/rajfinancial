using System.Text.Json.Serialization;
using MemoryPack;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Shared.Contracts.Assets.Metadata;

/// <summary>
///     Polymorphic interface for per-type asset metadata.
///     Uses MemoryPack union tags in MemoryPack and a <c>type</c> discriminator in JSON.
/// </summary>
/// <remarks>
///     Each asset type has a corresponding metadata record implementing this interface.
///     The union tag or the JSON discriminator determines which concrete type to deserialize.
///     The JSON discriminator is the matching <see cref="AssetType"/> name, for example
///     <c>{ "type": "Vehicle", "make": "..." }</c>.
///     <para>
///         Metadata is stored as plain JSON, so it never carries an account, policy or routing
///         number, an EIN or a VIN. Those travel in <see cref="AssetSensitiveChanges"/>. The metadata
///         records reject unknown JSON properties, so such a value cannot be sent here by mistake.
///     </para>
/// </remarks>
[MemoryPackable]
[MemoryPackUnion(0, typeof(VehicleMetadata))]
[MemoryPackUnion(1, typeof(RealEstateMetadata))]
[MemoryPackUnion(2, typeof(InvestmentMetadata))]
[MemoryPackUnion(3, typeof(RetirementMetadata))]
[MemoryPackUnion(4, typeof(BankAccountMetadata))]
[MemoryPackUnion(5, typeof(InsuranceMetadata))]
[MemoryPackUnion(6, typeof(BusinessMetadata))]
[MemoryPackUnion(7, typeof(PersonalPropertyMetadata))]
[MemoryPackUnion(8, typeof(CollectibleMetadata))]
[MemoryPackUnion(9, typeof(CryptocurrencyMetadata))]
[MemoryPackUnion(10, typeof(IntellectualPropertyMetadata))]
[MemoryPackUnion(11, typeof(OtherAssetMetadata))]
[GenerateTypeScript]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VehicleMetadata), nameof(AssetType.Vehicle))]
[JsonDerivedType(typeof(RealEstateMetadata), nameof(AssetType.RealEstate))]
[JsonDerivedType(typeof(InvestmentMetadata), nameof(AssetType.Investment))]
[JsonDerivedType(typeof(RetirementMetadata), nameof(AssetType.Retirement))]
[JsonDerivedType(typeof(BankAccountMetadata), nameof(AssetType.BankAccount))]
[JsonDerivedType(typeof(InsuranceMetadata), nameof(AssetType.Insurance))]
[JsonDerivedType(typeof(BusinessMetadata), nameof(AssetType.Business))]
[JsonDerivedType(typeof(PersonalPropertyMetadata), nameof(AssetType.PersonalProperty))]
[JsonDerivedType(typeof(CollectibleMetadata), nameof(AssetType.Collectible))]
[JsonDerivedType(typeof(CryptocurrencyMetadata), nameof(AssetType.Cryptocurrency))]
[JsonDerivedType(typeof(IntellectualPropertyMetadata), nameof(AssetType.IntellectualProperty))]
[JsonDerivedType(typeof(OtherAssetMetadata), nameof(AssetType.Other))]
public partial interface IAssetMetadata;
