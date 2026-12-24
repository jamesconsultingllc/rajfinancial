using MemoryPack;

namespace RajFinancial.Shared.Contracts.Assets;

/// <summary>
///     The protected values of an asset in masked form. All four fields are always present, whatever
///     the asset type, and are the same for the owner, a grantee and an administrator.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record AssetSensitiveDto
{
    /// <summary>Account number, or the policy number of an insurance asset. Last 4 characters visible.</summary>
    [MemoryPackOrder(0)]
    public SensitiveValueDto AccountNumber { get; init; } = new();

    /// <summary>ABA routing number. Last 4 characters visible.</summary>
    [MemoryPackOrder(1)]
    public SensitiveValueDto RoutingNumber { get; init; } = new();

    /// <summary>Employer Identification Number. Last 4 characters visible.</summary>
    [MemoryPackOrder(2)]
    public SensitiveValueDto Ein { get; init; } = new();

    /// <summary>Vehicle Identification Number. Last 6 characters visible.</summary>
    [MemoryPackOrder(3)]
    public SensitiveValueDto Vin { get; init; } = new();
}
