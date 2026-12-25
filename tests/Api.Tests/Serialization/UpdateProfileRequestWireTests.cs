using AwesomeAssertions;
using MemoryPack;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Api.Tests.Serialization;

/// <summary>
///     The bytes the React client sends to PUT /api/profile/me.
/// </summary>
public class UpdateProfileRequestWireTests
{
    [Fact]
    public void OnlyACurrency_AsTheClientWritesIt_LeavesTheOtherFieldsNull()
    {
        // Written by the generated TypeScript serializer for a request with only currency = "EUR".
        var bytes = Convert.FromHexString("04fffffffffffffffffffffffffcffffff03000000455552");

        var request = MemoryPackSerializer.Deserialize<UpdateProfileRequest>(bytes);

        request.Should().Be(new UpdateProfileRequest { Currency = "EUR" });
    }
}
