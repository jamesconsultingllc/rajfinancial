using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Tests.Observability;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;
using AssetServiceImpl = RajFinancial.Api.Services.AssetService.AssetService;

namespace RajFinancial.Api.Tests.Services.AssetService;

/// <summary>
///     Disposal on a relational database. <see cref="AssetServiceSqlServerTests"/> repeats the changes
///     that overlap on SQL Server.
/// </summary>
public sealed class AssetDisposalServiceTests : IDisposable
{
    private const string OLD_VERSION = "00000000000000ff";
    private const string NOTES = "Synthetic private note";
    private const double PRICE = 7654.321;

    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid ReaderId = Guid.NewGuid();
    private static readonly Guid WriterId = Guid.NewGuid();
    private static readonly DateTime PurchaseDate = new(2026, 1, 10, 15, 0, 0, DateTimeKind.Utc);

    private static readonly DisposeAssetRequest Request = new()
    {
        DisposalDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), DisposalPrice = PRICE, DisposalNotes = NOTES
    };

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly Mock<IAuthorizationService> authorization = new();
    private readonly Mock<ILogger<AssetDisposalService>> logger = new();

    public AssetDisposalServiceTests()
    {
        connection.Open();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        authorization
            .Setup(a => a.CheckAccessAsync(It.IsAny<Guid>(), OwnerId, DataCategories.Assets, It.IsAny<AccessType>()))
            .ReturnsAsync((Guid user, Guid _, string _, AccessType access) =>
            {
                if (user == OwnerId)
                    return AccessDecision.Grant(AccessDecisionReason.ResourceOwner, AccessType.Owner);
                if (user == WriterId)
                    return AccessDecision.Grant(AccessDecisionReason.DataAccessGrant, AccessType.Full);
                return user == ReaderId && access == AccessType.Read
                    ? AccessDecision.Grant(AccessDecisionReason.DataAccessGrant, AccessType.Read)
                    : AccessDecision.Deny();
            });

        using var db = NewContext();
        db.Database.EnsureCreated();
        db.Set<UserProfileEntity>().Add(new UserProfileEntity { Id = OwnerId, Email = "owner@example.test", DisplayName = "Test Owner" });
        db.SaveChanges();
    }

    public void Dispose() => connection.Dispose();

    [Fact]
    public async Task Disposing_and_restoring_change_only_the_disposal()
    {
        var created = await CreateAsync();

        var disposed = await RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, created.Version));

        disposed.Should().BeEquivalentTo(new
        {
            created.Id, created.Name, IsDisposed = true, Request.DisposalDate, DisposalPrice = (double?)7654.32, DisposalNotes = NOTES,
            PurchaseDate = (DateTime?)PurchaseDate
        });
        disposed.Version.Should().NotBe(created.Version);
        disposed.UpdatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(30));

        var restored = await RunAsync(s => s.RestoreAsync(OwnerId, created.Id, disposed.Version));

        restored.Should().BeEquivalentTo(new
        {
            created.Id, IsDisposed = false, DisposalDate = (DateTime?)null, DisposalPrice = (double?)null, DisposalNotes = (string?)null,
            PurchaseDate = (DateTime?)PurchaseDate
        });
        restored.Version.Should().NotBe(disposed.Version);
        (await FindAsync(created.Id)).Should().BeEquivalentTo(new
        {
            IsDisposed = false, DisposalDate = (DateTimeOffset?)null, DisposalPrice = (decimal?)null, DisposalNotes = (string?)null
        });
    }

    [Fact]
    public async Task A_date_without_a_time_zone_is_stored_as_UTC()
    {
        var created = await CreateAsync();
        var date = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Unspecified);

        await RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request with { DisposalDate = date }, created.Version));

        (await FindAsync(created.Id)).DisposalDate.Should().Be(new DateTimeOffset(date, TimeSpan.Zero));
    }

    [Fact]
    public async Task The_disposal_may_be_on_the_purchase_day_but_not_before_it()
    {
        var created = await CreateAsync();

        var tooEarly = () => RunAsync(s => s.DisposeAsync(
            OwnerId, created.Id, Request with { DisposalDate = PurchaseDate.AddDays(-1) }, created.Version));
        await ShouldRefuseDatesAsync(tooEarly, nameof(DisposeAssetRequest.DisposalDate));
        (await FindAsync(created.Id)).IsDisposed.Should().BeFalse();

        // Earlier on the same day: the time of day does not count.
        var disposed = await RunAsync(s => s.DisposeAsync(
            OwnerId, created.Id, Request with { DisposalDate = PurchaseDate.Date }, created.Version));
        disposed.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task An_update_cannot_move_the_purchase_after_the_disposal()
    {
        var created = await CreateAsync();
        var disposed = await RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, created.Version));
        var update = new UpdateAssetRequest { Name = "Sample", Type = AssetType.Other, CurrentValue = 1 };

        await using var db = NewContext();
        var tooLate = () => NewAssetService(db).UpdateAssetAsync(
            OwnerId, created.Id, update with { PurchaseDate = Request.DisposalDate!.Value.AddDays(1) }, disposed.Version);
        await ShouldRefuseDatesAsync(tooLate, nameof(UpdateAssetRequest.PurchaseDate));

        await using var other = NewContext();
        var updated = await NewAssetService(other).UpdateAssetAsync(
            OwnerId, created.Id, update with { PurchaseDate = Request.DisposalDate }, disposed.Version);
        updated.IsDisposed.Should().BeTrue("an update does not restore the asset");
        (await FindAsync(created.Id)).DisposalNotes.Should().Be(NOTES);
    }

    [Fact]
    public async Task Each_change_is_refused_in_the_state_it_leads_to()
    {
        var created = await CreateAsync();

        var restore = () => RunAsync(s => s.RestoreAsync(OwnerId, created.Id, created.Version));
        (await restore.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.NotDisposed);

        var disposed = await RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, created.Version));
        var again = () => RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, disposed.Version));
        (await again.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.AlreadyDisposed);
    }

    [Fact]
    public async Task A_stale_version_is_reported_before_the_state()
    {
        var created = await CreateAsync();

        var dispose = () => RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, OLD_VERSION));
        var restore = () => RunAsync(s => s.RestoreAsync(OwnerId, created.Id, OLD_VERSION));

        foreach (var change in new[] { dispose, restore })
            (await change.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.VersionStale);
        (await FindAsync(created.Id)).IsDisposed.Should().BeFalse();
    }

    [Fact]
    public async Task Without_write_access_the_asset_does_not_exist()
    {
        var created = await CreateAsync();

        foreach (var user in new[] { ReaderId, Guid.NewGuid() })
        {
            var dispose = () => RunAsync(s => s.DisposeAsync(user, created.Id, Request, created.Version));
            var restore = () => RunAsync(s => s.RestoreAsync(user, created.Id, OLD_VERSION));
            var missing = () => RunAsync(s => s.DisposeAsync(user, Guid.NewGuid(), Request, created.Version));

            foreach (var change in new[] { dispose, restore, missing })
                (await change.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(AssetErrorCodes.NotFound);
        }

        var disposed = await RunAsync(s => s.DisposeAsync(WriterId, created.Id, Request, created.Version));
        (await RunAsync(s => s.RestoreAsync(WriterId, created.Id, disposed.Version))).IsDisposed.Should().BeFalse();
    }

    [Fact]
    public async Task Logs_and_telemetry_do_not_carry_the_details_of_the_disposal()
    {
        List<Activity> activities = [];
        var scope = new TelemetryTestScope();
        using var listener = new ActivityListener
        {
            // By name: this also runs while AssetsTelemetry creates its source, when the field is still null.
            ShouldListenTo = source => source.Name == ObservabilityDomains.Assets,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                scope.IsCurrent ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (scope.IsCurrent)
                    activities.Add(activity);
            }
        };
        ActivitySource.AddActivityListener(listener);
        var created = await CreateAsync();

        var disposed = await RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, created.Version));
        var again = () => RunAsync(s => s.DisposeAsync(OwnerId, created.Id, Request, disposed.Version));
        await again.Should().ThrowAsync<ConflictException>();
        await RunAsync(s => s.RestoreAsync(OwnerId, created.Id, disposed.Version));

        activities.Select(a => a.OperationName).Should().Equal(
            AssetsTelemetry.ActivityCreateService,
            AssetsTelemetry.ActivityDisposeService,
            AssetsTelemetry.ActivityDisposeService,
            AssetsTelemetry.ActivityRestoreService);
        var texts = activities.SelectMany(a => a.TagObjects.Select(t => $"{t.Value}").Append($"{a.StatusDescription}")
            .Concat(a.Events.SelectMany(e => e.Tags.Select(t => $"{t.Value}")))).ToList();
        texts.AddRange(logger.Invocations.Where(i => i.Method.Name == nameof(ILogger.Log)).Select(i => $"{i.Arguments[2]}"));
        texts.Should().Contain(text => text.Contains("disposed by user"));
        texts.Should().NotContain(text => text.Contains(NOTES) || text.Contains("7654") || text.Contains("Sample"));
    }

    private static async Task ShouldRefuseDatesAsync<T>(Func<Task<T>> change, string field)
    {
        var refusal = (await change.Should().ThrowAsync<ValidationException>()).Which;
        refusal.ErrorCode.Should().Be(AssetErrorCodes.DisposalBeforePurchase);
        refusal.Errors.Should().ContainKey(field);
    }

    private async Task<AssetDto> CreateAsync()
    {
        await using var db = NewContext();
        return await NewAssetService(db).CreateAssetAsync(OwnerId, new CreateAssetRequest
        {
            Name = "Sample", Type = AssetType.Other, CurrentValue = 1, PurchaseDate = PurchaseDate
        });
    }

    private async Task<AssetDetailDto> RunAsync(Func<AssetDisposalService, Task<AssetDetailDto>> action)
    {
        await using var db = NewContext();
        return await action(new AssetDisposalService(db, authorization.Object, logger.Object));
    }

    private AssetServiceImpl NewAssetService(ApplicationDbContext db) => new(
        db, authorization.Object, new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()), NullLogger<AssetServiceImpl>.Instance);

    private async Task<Asset> FindAsync(Guid id)
    {
        await using var db = NewContext();
        return await db.Assets.AsNoTracking().SingleAsync(a => a.Id == id);
    }

    private SqliteApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
}
