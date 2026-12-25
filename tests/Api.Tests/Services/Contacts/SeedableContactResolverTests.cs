using AwesomeAssertions;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Contacts;
using RajFinancial.Shared.Contracts.Entities;

namespace RajFinancial.Api.Tests.Services.Contacts;

/// <summary>Tests for <see cref="SeedableContactResolver"/>.</summary>
public class SeedableContactResolverTests
{
    private static readonly Guid ContactId = Guid.Parse("cccc0000-0000-0000-0000-000000000003");
    private static readonly Guid OwnerId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid OtherUserId = Guid.Parse("dddd0000-0000-0000-0000-000000000004");

    [Fact]
    public async Task EnsureOwnedByAsync_WhenSeededForTheUser_Succeeds()
    {
        var resolver = new SeedableContactResolver();
        resolver.Seed(ContactId, OwnerId);

        var act = () => resolver.EnsureOwnedByAsync(ContactId, OwnerId);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task EnsureOwnedByAsync_WhenOwnedBySomeoneElse_ThrowsNotFoundWithoutUserIds()
    {
        var resolver = new SeedableContactResolver();
        resolver.Seed(ContactId, OwnerId);

        var act = () => resolver.EnsureOwnedByAsync(ContactId, OtherUserId);

        var exception = (await act.Should().ThrowAsync<NotFoundException>()).Which;
        exception.ErrorCode.Should().Be(EntityErrorCodes.RoleContactNotFound);
        // The 404 message reaches the client: it must not name the caller or the real owner.
        exception.Message.Should().NotContain(OtherUserId.ToString()).And.NotContain(OwnerId.ToString());
    }

    [Fact]
    public async Task EnsureOwnedByAsync_WhenNotSeeded_ThrowsNotFound()
    {
        var resolver = new SeedableContactResolver();

        var act = () => resolver.EnsureOwnedByAsync(ContactId, OwnerId);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Message
            .Should().NotContain(OwnerId.ToString());
    }
}
