using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using AssetServiceImpl = RajFinancial.Api.Services.AssetService.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Type changes on the in-memory database that the application registers in Development when no
///     connection string is set.
/// </summary>
public sealed class AssetServiceInMemoryTests : IDisposable
{
    private const string OLD_VERSION = "00000000000000ff";
    private const string ACCOUNT_NUMBER = "TEST-0000-1234";

    private readonly Guid ownerId = Guid.NewGuid();
    private readonly ServiceProvider services = new ServiceCollection()
        .AddLogging()
        .AddApplicationDatabase(
            new ConfigurationBuilder().Build(),
            Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Development))
        .BuildServiceProvider();

    public void Dispose() => services.Dispose();

    [Fact]
    public async Task A_type_change_keeps_the_asset_in_both_directions()
    {
        var created = await CreateAsync();
        var original = await FindAsync(created.Id);

        var depreciable = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Depreciable, created.Version));

        depreciable.IsDepreciable.Should().BeTrue();
        depreciable.Version.Should().NotBe(created.Version);
        (await FindAsync(created.Id)).Should().BeOfType<DepreciableAsset>().Which.UsefulLifeMonths.Should().Be(60);
        await ShouldKeepTheRestAsync(original);

        // A later change of the same kind must find the row as well.
        var renamed = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Depreciable with { Name = "Renamed" }, depreciable.Version));
        var plain = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Plain, renamed.Version));

        plain.IsDepreciable.Should().BeFalse();
        (await FindAsync(created.Id)).Should().BeOfType<Asset>();
        await ShouldKeepTheRestAsync(original);

        var again = await RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Plain with { Name = "Renamed" }, plain.Version));
        again.Name.Should().Be("Renamed");
        await RunAsync(async s =>
        {
            await s.DeleteAssetAsync(ownerId, created.Id, again.Version);
            return true;
        });
        (await CountAsync(created.Id)).Should().Be(0);
    }

    [Fact]
    public async Task A_type_change_with_a_stale_version_changes_nothing()
    {
        var created = await CreateAsync();

        var change = () => RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Depreciable, OLD_VERSION));

        (await change.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
        (await FindAsync(created.Id)).Should().BeOfType<Asset>();
    }

    [Fact]
    public async Task A_change_saved_while_the_type_changes_is_not_overwritten()
    {
        var created = await CreateAsync();

        var change = () => RunAsync(
            s => s.UpdateAssetAsync(ownerId, created.Id, Depreciable, created.Version),
            whileRunning: () => RunAsync(s => s.UpdateAssetAsync(ownerId, created.Id, Plain with { Name = "Other" }, created.Version)));

        (await change.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
        (await CountAsync(created.Id)).Should().Be(1);
        (await FindAsync(created.Id)).Should().BeOfType<Asset>().Which.Name.Should().Be("Other");
    }

    private static UpdateAssetRequest Plain => new() { Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1 };

    private static UpdateAssetRequest Depreciable => new()
    {
        Name = "Sample", Type = AssetType.Vehicle, CurrentValue = 1,
        DepreciationMethod = DepreciationMethod.StraightLine, UsefulLifeMonths = 60, SalvageValue = 10
    };

    private async Task ShouldKeepTheRestAsync(Asset original)
    {
        (await CountAsync(original.Id)).Should().Be(1);
        (await FindAsync(original.Id)).Should().BeEquivalentTo(new
        {
            original.Id, original.UserId, original.CreatedAt, original.ProtectedValues, original.ProtectedValueSuffixes
        });
    }

    private Task<AssetDto> CreateAsync() => RunAsync(s => s.CreateAssetAsync(ownerId, new CreateAssetRequest
    {
        Name = "Sample", Type = AssetType.BankAccount, CurrentValue = 1,
        Sensitive = new AssetSensitiveChanges
        {
            AccountNumber = new SensitiveFieldChange { Op = SensitiveFieldOperation.Replace, Value = ACCOUNT_NUMBER }
        }
    }));

    private async Task<T> RunAsync<T>(Func<AssetServiceImpl, Task<T>> action, Func<Task>? whileRunning = null)
    {
        await using var scope = services.CreateAsyncScope();
        var authorization = new Mock<IAuthorizationService>();
        authorization
            .Setup(a => a.CheckAccessAsync(ownerId, ownerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .Returns(async () =>
            {
                // The service has read the asset when it checks the access.
                if (whileRunning is not null)
                    await whileRunning();
                return AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner);
            });
        return await action(new AssetServiceImpl(
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            authorization.Object,
            new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()),
            NullLogger<AssetServiceImpl>.Instance));
    }

    private async Task<Asset> FindAsync(Guid id)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Assets.AsNoTracking().SingleAsync(a => a.Id == id);
    }

    private async Task<int> CountAsync(Guid id)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Assets.CountAsync(a => a.Id == id);
    }
}
