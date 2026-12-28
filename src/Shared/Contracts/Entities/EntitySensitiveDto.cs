using MemoryPack;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Shared.Contracts.Entities;

/// <summary>
///     The protected values of an entity in masked form. They are the same for the owner, a grantee
///     and an administrator.
/// </summary>
[MemoryPackable(SerializeLayout.Explicit)]
[GenerateTypeScript]
public sealed partial record EntitySensitiveDto
{
    /// <summary>Employer Identification Number of a business or trust. Last 4 characters visible.</summary>
    [MemoryPackOrder(0)]
    public SensitiveValueDto Ein { get; init; } = new();
}
