using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Entities.Access;

namespace RajFinancial.Api.Tests.Services.AssetService;

public sealed class AssetValueReaderTests
{
    [Fact]
    public async Task A_refused_access_check_stops_the_read_before_the_database()
    {
        var userId = Guid.NewGuid();
        var authorization = new Mock<IAuthorizationService>(MockBehavior.Strict);
        authorization
            .Setup(a => a.CheckAccessAsync(userId, userId, DataCategories.Assets, AccessType.Read))
            .ReturnsAsync(AccessDecision.Deny());
        // The database has no tables, so any query would fail in another way.
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        var reader = new AssetValueReader(db, authorization.Object);

        var read = () => reader.GetOwnPageAsync(userId, null, 0, 25, CancellationToken.None);
        var summary = () => reader.GetOwnSummaryAsync(userId, CancellationToken.None);

        await read.Should().ThrowAsync<NotFoundException>();
        await summary.Should().ThrowAsync<NotFoundException>();
    }
}
