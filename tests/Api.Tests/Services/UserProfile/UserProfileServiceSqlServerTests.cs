using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Services.UserProfile;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Api.Tests.Services.UserProfile;

/// <summary>
///     Overlapping requests against SQL Server: the second one commits between the first
///     one's read and its write.
/// </summary>
public sealed class UserProfileServiceSqlServerTests(SqlServerTestDatabase database)
    : IClassFixture<SqlServerTestDatabase>
{
    private static UpdateProfileRequest Only(
        string? displayName = null, string? timezone = null, string? currency = null) => new()
    {
        DisplayName = displayName,
        Locale = null,
        Timezone = timezone,
        Currency = currency
    };

    private async Task<Shared.Entities.Users.UserProfile> SignInAsync(
        Guid userId, string tokenName, Func<Task>? beforeSave = null)
    {
        await using var db = database.NewContext(beforeSave);
        return await new UserProfileService(db, NullLogger<UserProfileService>.Instance)
            .EnsureProfileExistsAsync(userId, "user@example.com", tokenName, ["Client"]);
    }

    private async Task SaveAsync(Guid userId, UpdateProfileRequest request, Func<Task>? beforeSave = null)
    {
        await using var db = database.NewContext(beforeSave);
        await new UserProfileService(db, NullLogger<UserProfileService>.Instance)
            .UpdateProfileAsync(userId, request);
    }

    private async Task<Shared.Entities.Users.UserProfile> StoredAsync(Guid userId)
    {
        await using var db = database.NewContext();
        return await db.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == userId);
    }

    private static Func<Task> Once(Func<Task> action)
    {
        var done = false;
        return async () =>
        {
            if (done)
                return;
            done = true;
            await action();
        };
    }

    /// <param name="savedBefore">Whether the profile already has stored preferences.</param>
    [SqlServerFact]
    public Task ClaimSync_OverlappingTheFirstNameSave_KeepsTheUsersName() =>
        AssertNameSurvivesAsync(savedBefore: false);

    [SqlServerFact]
    public Task ClaimSync_OverlappingANameSaveOverStoredPreferences_KeepsTheUsersName() =>
        AssertNameSurvivesAsync(savedBefore: true);

    private async Task AssertNameSurvivesAsync(bool savedBefore)
    {
        var userId = Guid.NewGuid();
        await SignInAsync(userId, "Token Name");
        if (savedBefore)
            await SaveAsync(userId, Only(currency: "EUR"));

        var synced = await SignInAsync(
            userId, "Renamed In Entra", Once(() => SaveAsync(userId, Only(displayName: "My Own Name"))));

        synced.DisplayName.Should().Be("My Own Name");
        (await StoredAsync(userId)).DisplayName.Should().Be("My Own Name");
    }

    [SqlServerFact]
    public async Task Save_OverlappingAnotherSave_KeepsBothChanges()
    {
        var userId = Guid.NewGuid();
        await SignInAsync(userId, "Token Name");

        await SaveAsync(userId, Only(currency: "EUR"), Once(() => SaveAsync(userId, Only(timezone: "Europe/Paris"))));

        UserPreferencesJson.Read((await StoredAsync(userId)).PreferencesJson)
            .Should().Be(("en-US", "Europe/Paris", "EUR"));
    }
}
