using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.UserProfile;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
///     Tier propagation contract for <see cref="UserProfileProvisioningMiddleware" />:
///     the caller's <see cref="UserProfile.SubscriptionTier" /> must land in
///     <c>FunctionContext.Items[<see cref="FunctionContextKeys.SubscriptionTier" />]</c>
///     so the downstream rate-limit resolver can pick the per-tier policy
///     without a second DB round-trip.
/// </summary>
public sealed class UserProfileProvisioningMiddlewareTierTests
{
    private static readonly Guid TestUserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000010");

    private static (UserProfileProvisioningMiddleware mw, Mock<IUserProfileService> svc) Build()
    {
        var logger = new Mock<ILogger<UserProfileProvisioningMiddleware>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var svc = new Mock<IUserProfileService>();
        return (new UserProfileProvisioningMiddleware(logger.Object), svc);
    }

    private static TestFunctionContext AuthCtx(Mock<IUserProfileService> svc)
    {
        var ctx = new TestFunctionContext
        {
            Items =
            {
                [FunctionContextKeys.IsAuthenticated] = true,
                [FunctionContextKeys.UserId] = TestUserId.ToString(),
                [FunctionContextKeys.UserIdGuid] = TestUserId,
                [FunctionContextKeys.UserEmail] = "u@rajfinancial.com",
                [FunctionContextKeys.UserName] = "U",
                [FunctionContextKeys.UserRoles] = (IReadOnlyList<string>)["Client"],
            },
        };
        var services = new ServiceCollection();
        services.AddSingleton(svc.Object);
        ctx.InstanceServices = services.BuildServiceProvider();
        return ctx;
    }

    [Fact]
    public async Task Sets_SubscriptionTier_in_context_items_from_returned_profile()
    {
        var (mw, svc) = Build();
        var ctx = AuthCtx(svc);
        svc.Setup(s => s.EnsureProfileExistsAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserProfile { Id = TestUserId, SubscriptionTier = SubscriptionTier.Free });

        await mw.Invoke(ctx, _ => Task.CompletedTask);

        ctx.Items.TryGetValue(FunctionContextKeys.SubscriptionTier, out var tier).Should().BeTrue();
        tier.Should().Be(SubscriptionTier.Free);
    }

    [Fact]
    public async Task Preserves_Premium_default_when_profile_is_premium()
    {
        var (mw, svc) = Build();
        var ctx = AuthCtx(svc);
        svc.Setup(s => s.EnsureProfileExistsAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserProfile { Id = TestUserId, SubscriptionTier = SubscriptionTier.Premium });

        await mw.Invoke(ctx, _ => Task.CompletedTask);

        ctx.Items[FunctionContextKeys.SubscriptionTier].Should().Be(SubscriptionTier.Premium);
    }
}
