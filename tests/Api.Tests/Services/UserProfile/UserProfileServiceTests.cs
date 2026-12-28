using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Data;
using RajFinancial.Api.Services.UserProfile;
using RajFinancial.Shared.Contracts.Auth;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Services.UserProfile;

/// <summary>
/// TDD unit tests for <see cref="UserProfileService"/>.
/// Tests JIT provisioning logic: create on first access, sync mutable claims,
/// role mapping with priority, and LastLoginAt stamping.
/// </summary>
public sealed class UserProfileServiceTests : IDisposable
{
    private readonly ApplicationDbContext dbContext;
    private readonly Mock<ILogger<UserProfileService>> loggerMock;

    // Fixed test GUIDs
    private static readonly Guid UserId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid TenantId = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid UnknownUserId = Guid.Parse("cccc0000-0000-0000-0000-000000000003");

    private readonly string databaseName = Guid.NewGuid().ToString();

    public UserProfileServiceTests()
    {
        dbContext = NewContext();
        loggerMock = new Mock<ILogger<UserProfileService>>();
    }

    /// <summary>Another request's context on the same database.</summary>
    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(databaseName).Options);

    public void Dispose()
    {
        dbContext.Dispose();
    }

    private UserProfileService CreateService() => new(dbContext, loggerMock.Object);

    // =========================================================================
    // EnsureProfileExistsAsync — New user (JIT provisioning)
    // =========================================================================

    [Fact]
    public async Task EnsureProfileExists_NewUser_CreatesProfileWithCorrectId()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        profile.Id.Should().Be(UserId);
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_SetsEmail()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        profile.Email.Should().Be("user@rajfinancial.com");
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_SetsDisplayName()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        profile.DisplayName.Should().Be("John Doe");
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_DefaultsToClientRole()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        profile.Role.Should().Be(UserRole.Client);
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_SetsIsActiveToTrue()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        profile.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_SetsCreatedAtToRecent()
    {
        // Arrange
        var service = CreateService();
        var before = DateTime.UtcNow;

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        var after = DateTime.UtcNow;
        profile.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_SetsLastLoginAtToRecent()
    {
        // Arrange
        var service = CreateService();
        var before = DateTime.UtcNow;

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        var after = DateTime.UtcNow;
        profile.LastLoginAt.Should().NotBeNull();
        profile.LastLoginAt!.Value.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_PersistsToDatabase()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        var persisted = await dbContext.UserProfiles.FindAsync(UserId);
        persisted.Should().NotBeNull();
        persisted.Email.Should().Be("user@rajfinancial.com");
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_WithTenantId_SetsTenantId()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"], TenantId);

        // Assert
        profile.TenantId.Should().Be(TenantId);
    }

    [Fact]
    public async Task EnsureProfileExists_NewUser_WithNullDisplayName_SetsEmptyDisplayName()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", null, ["Client"]);

        // Assert
        profile.DisplayName.Should().BeEmpty();
    }

    // =========================================================================
    // EnsureProfileExistsAsync — Role mapping with priority
    // =========================================================================

    [Fact]
    public async Task EnsureProfileExists_WithAdministratorRole_MapsToAdministrator()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "admin@rajfinancial.com", "Admin User", ["Administrator"]);

        // Assert
        profile.Role.Should().Be(UserRole.Administrator);
    }

    [Fact]
    public async Task EnsureProfileExists_WithAdvisorRole_MapsToAdvisor()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "advisor@rajfinancial.com", "Advisor User", ["Advisor"]);

        // Assert
        profile.Role.Should().Be(UserRole.Advisor);
    }

    [Fact]
    public async Task EnsureProfileExists_WithMultipleRoles_MapsHighestPriority_AdminOverAdvisor()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "admin@rajfinancial.com", "Multi-Role User",
            ["Client", "Advisor", "Administrator"]);

        // Assert
        profile.Role.Should().Be(UserRole.Administrator);
    }

    [Fact]
    public async Task EnsureProfileExists_WithMultipleRoles_MapsHighestPriority_AdvisorOverClient()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "advisor@rajfinancial.com", "Multi-Role User",
            ["Client", "Advisor"]);

        // Assert
        profile.Role.Should().Be(UserRole.Advisor);
    }

    [Fact]
    public async Task EnsureProfileExists_WithEmptyRoles_DefaultsToClient()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "No Role User", []);

        // Assert
        profile.Role.Should().Be(UserRole.Client);
    }

    [Fact]
    public async Task EnsureProfileExists_WithUnknownRoleOnly_DefaultsToClient()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "Unknown Role User", ["SomeUnknownRole"]);

        // Assert
        profile.Role.Should().Be(UserRole.Client);
    }

    // =========================================================================
    // EnsureProfileExistsAsync — Returning user (sync mutable claims)
    // =========================================================================

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_UpdatesLastLoginAt()
    {
        // Arrange
        var service = CreateService();
        var initialProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Set LastLoginAt to a known past time
        initialProfile.LastLoginAt = DateTime.UtcNow.AddMinutes(-10);
        await dbContext.SaveChangesAsync();

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        updatedProfile.LastLoginAt.Should().BeCloseTo(
            DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_AlwaysUpdatesLastLoginAt()
    {
        // Arrange
        var service = CreateService();
        var initialProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Set LastLoginAt to a known past time so the update is detectable
        initialProfile.LastLoginAt = DateTime.UtcNow.AddMinutes(-1);
        await dbContext.SaveChangesAsync();
        var previousLastLogin = initialProfile.LastLoginAt;

        // Act — called again; LastLoginAt should always be refreshed
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert — LastLoginAt should have been updated to now
        updatedProfile.LastLoginAt.Should().BeAfter(previousLastLogin!.Value);
        updatedProfile.LastLoginAt.Should().BeCloseTo(
            DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_DoesNotChangeCreatedAt()
    {
        // Arrange
        var service = CreateService();
        var initialProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);
        var originalCreatedAt = initialProfile.CreatedAt;

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        updatedProfile.CreatedAt.Should().Be(originalCreatedAt);
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_DoesNotCreateDuplicateProfile()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Act
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        var count = await dbContext.UserProfiles.CountAsync();
        count.Should().Be(1);
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_SyncsChangedEmail()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "old@rajfinancial.com", "John Doe", ["Client"]);

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "new@rajfinancial.com", "John Doe", ["Client"]);

        // Assert
        updatedProfile.Email.Should().Be("new@rajfinancial.com");
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_SyncsChangedDisplayName()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "Old Name", ["Client"]);

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "New Name", ["Client"]);

        // Assert
        updatedProfile.DisplayName.Should().Be("New Name");
    }

    [Fact]
    public async Task DisplayNameChanges_LogTheUserIdAndNoName()
    {
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var service = CreateService();
        await service.EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "qzmk-first", ["Client"]);

        await service.EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "qzmk-synced", ["Client"]);
        await service.UpdateProfileAsync(UserId, new UpdateProfileRequest
        {
            DisplayName = "qzmk-typed",
            Locale = "es-MX",
            Timezone = "America/Chicago",
            Currency = "EUR"
        });

        var logged = loggerMock.Invocations.Where(i => i.Method.Name == nameof(ILogger.Log))
            .Select(i => i.Arguments[2]!.ToString()).ToList();
        logged.Should().NotContain(line => line!.Contains("qzmk"));
        logged.Should().Contain($"Syncing display name for {UserId}")
            .And.Contain($"Updated profile for user {UserId}");
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_SyncsChangedRole()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Administrator"]);

        // Assert
        updatedProfile.Role.Should().Be(UserRole.Administrator);
    }

    [Fact]
    public async Task EnsureProfileExists_ReturningUser_SetsUpdatedAt()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "Old Name", ["Client"]);
        var before = DateTime.UtcNow;

        // Act
        var updatedProfile = await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "New Name", ["Client"]);

        // Assert
        var after = DateTime.UtcNow;
        updatedProfile.UpdatedAt.Should().NotBeNull();
        updatedProfile.UpdatedAt!.Value.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    // =========================================================================
    // Display name ownership: the user's own edit wins over the token claim
    // =========================================================================

    private static UpdateProfileRequest SaveRequest(string displayName) => new()
    {
        DisplayName = displayName,
        Locale = "en-US",
        Timezone = "America/New_York",
        Currency = "USD"
    };

    private Task<Shared.Entities.Users.UserProfile> SignInAsync(string? tokenName) =>
        CreateService().EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", tokenName, ["Client"]);

    [Theory]
    [InlineData("Token Name")]
    [InlineData("Renamed In Entra")]
    [InlineData("")]
    [InlineData(null)]
    public async Task EnsureProfileExists_AfterUserChangedDisplayName_KeepsTheUsersName(string? tokenName)
    {
        // Arrange
        await SignInAsync("Token Name");
        await CreateService().UpdateProfileAsync(UserId, SaveRequest("My Own Name"));

        // Act
        var profile = await SignInAsync(tokenName);

        // Assert
        profile.DisplayName.Should().Be("My Own Name");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task EnsureProfileExists_WithoutNameClaim_KeepsTheStoredName(string? tokenName)
    {
        // Arrange
        await SignInAsync("Token Name");

        // Act
        var profile = await SignInAsync(tokenName);

        // Assert
        profile.DisplayName.Should().Be("Token Name");
    }

    [Fact]
    public async Task EnsureProfileExists_ProvisionedWithoutName_TakesTheClaimWhenItAppears()
    {
        // Arrange
        await SignInAsync(null);

        // Act
        var profile = await SignInAsync("Token Name");

        // Assert
        profile.DisplayName.Should().Be("Token Name");
    }

    [Fact]
    public async Task EnsureProfileExists_AfterSaveThatKeptTheName_StillSyncsTheClaimName()
    {
        // Arrange: the user saved preferences but did not edit the name
        await SignInAsync("Token Name");
        await CreateService().UpdateProfileAsync(UserId, SaveRequest("Token Name"));

        // Act
        var profile = await SignInAsync("Renamed In Entra");

        // Assert
        profile.DisplayName.Should().Be("Renamed In Entra");
    }

    [Fact]
    public async Task EnsureProfileExists_AfterNameEditThenAnotherSave_KeepsTheUsersName()
    {
        // Arrange
        await SignInAsync("Token Name");
        await CreateService().UpdateProfileAsync(UserId, SaveRequest("My Own Name"));
        await CreateService().UpdateProfileAsync(UserId, SaveRequest("My Own Name"));

        // Act
        var profile = await SignInAsync("Token Name");

        // Assert
        profile.DisplayName.Should().Be("My Own Name");
    }

    [Fact]
    public async Task EnsureProfileExists_AfterUserChangedDisplayName_StillSyncsEmailAndRole()
    {
        // Arrange
        await SignInAsync("Token Name");
        await CreateService().UpdateProfileAsync(UserId, SaveRequest("My Own Name"));

        // Act
        var profile = await CreateService().EnsureProfileExistsAsync(
            UserId, "new@rajfinancial.com", "Token Name", ["Administrator"]);

        // Assert
        profile.Email.Should().Be("new@rajfinancial.com");
        profile.Role.Should().Be(UserRole.Administrator);
        profile.DisplayName.Should().Be("My Own Name");
    }

    // =========================================================================
    // Preferences the settings form does not send
    // =========================================================================

    [Fact]
    public async Task UpdateProfile_KeepsPreferencesItDoesNotEdit()
    {
        // Arrange
        var stored = await SignInAsync("Token Name");
        stored.PreferencesJson =
            """{"theme":"dark","notifications":{"digest":false},"currency":"GBP"}""";
        await dbContext.SaveChangesAsync();

        // Act
        var result = await CreateService().UpdateProfileAsync(UserId, SaveRequest("Token Name"));

        // Assert
        var preferences = JsonDocument.Parse(result!.PreferencesJson!).RootElement;
        preferences.GetProperty("theme").GetString().Should().Be("dark");
        preferences.GetProperty("notifications").GetProperty("digest").GetBoolean().Should().BeFalse();
        preferences.GetProperty("currency").GetString().Should().Be("USD");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public async Task UpdateProfile_WithUnreadablePreferences_ReplacesThem(string preferencesJson)
    {
        // Arrange
        var stored = await SignInAsync("Token Name");
        stored.PreferencesJson = preferencesJson;
        await dbContext.SaveChangesAsync();

        // Act
        var result = await CreateService().UpdateProfileAsync(UserId, SaveRequest("Token Name"));

        // Assert
        var preferences = JsonDocument.Parse(result!.PreferencesJson!).RootElement;
        preferences.GetProperty("currency").GetString().Should().Be("USD");
    }

    // =========================================================================
    // GetByIdAsync
    // =========================================================================

    [Fact]
    public async Task GetById_ExistingUser_ReturnsProfile()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "user@rajfinancial.com", "John Doe", ["Client"]);

        // Act
        var profile = await service.GetByIdAsync(UserId);

        // Assert
        profile.Should().NotBeNull();
        profile.Id.Should().Be(UserId);
        profile.Email.Should().Be("user@rajfinancial.com");
        profile.DisplayName.Should().Be("John Doe");
    }

    [Fact]
    public async Task GetById_UnknownUser_ReturnsNull()
    {
        // Arrange
        var service = CreateService();

        // Act
        var profile = await service.GetByIdAsync(UnknownUserId);

        // Assert
        profile.Should().BeNull();
    }

    [Fact]
    public async Task GetById_ReturnsAllPersistedFields()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(
            UserId, "admin@rajfinancial.com", "Admin User",
            ["Administrator"], TenantId);

        // Act
        var profile = await service.GetByIdAsync(UserId);

        // Assert
        profile.Should().NotBeNull();
        profile.Id.Should().Be(UserId);
        profile.Email.Should().Be("admin@rajfinancial.com");
        profile.DisplayName.Should().Be("Admin User");
        profile.Role.Should().Be(UserRole.Administrator);
        profile.TenantId.Should().Be(TenantId);
        profile.IsActive.Should().BeTrue();
        profile.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        profile.LastLoginAt.Should().NotBeNull();
    }

    // =========================================================================
    // UpdateProfileAsync
    // =========================================================================

    [Fact]
    public async Task UpdateProfile_ExistingUser_UpdatesDisplayName()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "Old Name", ["Client"]);
        var request = new UpdateProfileRequest
        {
            DisplayName = "New Name",
            Locale = "es-MX",
            Timezone = "America/Chicago",
            Currency = "EUR"
        };

        // Act
        var result = await service.UpdateProfileAsync(UserId, request);

        // Assert
        result.Should().NotBeNull();
        result.DisplayName.Should().Be("New Name");
    }

    [Fact]
    public async Task UpdateProfile_ExistingUser_SetsPreferencesJson()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "User", ["Client"]);
        var request = new UpdateProfileRequest
        {
            DisplayName = "User",
            Locale = "es-MX",
            Timezone = "America/Chicago",
            Currency = "EUR"
        };

        // Act
        var result = await service.UpdateProfileAsync(UserId, request);

        // Assert
        result.Should().NotBeNull();
        result.PreferencesJson.Should().Contain("es-MX");
        result.PreferencesJson.Should().Contain("America/Chicago");
        result.PreferencesJson.Should().Contain("EUR");
    }

    [Fact]
    public async Task UpdateProfile_ExistingUser_StampsUpdatedAt()
    {
        // Arrange
        var service = CreateService();
        await service.EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "User", ["Client"]);
        var request = new UpdateProfileRequest
        {
            DisplayName = "User",
            Locale = "en-US",
            Timezone = "America/New_York",
            Currency = "USD"
        };

        // Act
        var result = await service.UpdateProfileAsync(UserId, request);

        // Assert
        result.Should().NotBeNull();
        result.UpdatedAt.Should().NotBeNull();
        result.UpdatedAt!.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task UpdateProfile_NonExistentUser_ReturnsNull()
    {
        // Arrange
        var service = CreateService();
        var request = new UpdateProfileRequest
        {
            DisplayName = "Ghost",
            Locale = "en-US",
            Timezone = "America/New_York",
            Currency = "USD"
        };

        // Act
        var result = await service.UpdateProfileAsync(UnknownUserId, request);

        // Assert
        result.Should().BeNull();
    }

    // =========================================================================
    // A save carries only what the user edited
    // =========================================================================

    private static UpdateProfileRequest Only(
        string? displayName = null, string? timezone = null, string? currency = null) => new()
    {
        DisplayName = displayName,
        Locale = null,
        Timezone = timezone,
        Currency = currency
    };

    private async Task<Shared.Entities.Users.UserProfile> StoredAsync()
    {
        await using var other = NewContext();
        return await other.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == UserId);
    }

    [Fact]
    public async Task UpdateProfile_WithOnlyACurrency_LeavesEverythingElse()
    {
        // Arrange
        await SignInAsync("Token Name");
        await CreateService().UpdateProfileAsync(UserId, Only(timezone: "Europe/Paris"));

        // Act
        await CreateService().UpdateProfileAsync(UserId, Only(currency: "EUR"));

        // Assert
        var stored = await StoredAsync();
        stored.DisplayName.Should().Be("Token Name");
        UserPreferencesJson.Read(stored.PreferencesJson).Should().Be(("en-US", "Europe/Paris", "EUR"));
        UserPreferencesJson.IsDisplayNameSetByUser(stored.PreferencesJson).Should().BeFalse();
    }

    [Fact]
    public async Task UpdateProfile_AfterTheClaimNameChanged_DoesNotTakeOwnershipOfTheName()
    {
        // Arrange: the form loaded "Old Name", then the save request synced the new claim
        await SignInAsync("Old Name");
        await SignInAsync("New Name");

        // Act
        await CreateService().UpdateProfileAsync(UserId, Only(currency: "EUR"));
        var profile = await SignInAsync("Newer Name");

        // Assert
        profile.DisplayName.Should().Be("Newer Name");
    }

    [Fact]
    public async Task UpdateProfile_WithOnlyAName_KeepsItAsTheUsersName()
    {
        // Arrange
        await SignInAsync("Token Name");

        // Act
        await CreateService().UpdateProfileAsync(UserId, Only(displayName: "My Own Name"));
        var profile = await SignInAsync("Renamed In Entra");

        // Assert
        profile.DisplayName.Should().Be("My Own Name");
    }

    // =========================================================================
    // Overlapping requests for the same user
    // =========================================================================

    [Fact]
    public async Task EnsureProfileExists_OverlappingTheUsersNameSave_KeepsTheUsersName()
    {
        // Arrange: this request has read the profile, then the save commits
        await SignInAsync("Token Name");
        await using var slow = NewContext();
        await slow.UserProfiles.FindAsync(UserId);
        await CreateService().UpdateProfileAsync(UserId, Only(displayName: "My Own Name"));

        // Act
        var profile = await new UserProfileService(slow, loggerMock.Object)
            .EnsureProfileExistsAsync(UserId, "user@rajfinancial.com", "Renamed In Entra", ["Client"]);

        // Assert
        profile.DisplayName.Should().Be("My Own Name");
        (await StoredAsync()).DisplayName.Should().Be("My Own Name");
    }

    [Fact]
    public async Task UpdateProfile_OverlappingAnotherSave_KeepsBothChanges()
    {
        // Arrange
        await SignInAsync("Token Name");
        await using var slow = NewContext();
        await slow.UserProfiles.FindAsync(UserId);
        await CreateService().UpdateProfileAsync(UserId, Only(timezone: "Europe/Paris"));

        // Act
        await new UserProfileService(slow, loggerMock.Object).UpdateProfileAsync(UserId, Only(currency: "EUR"));

        // Assert
        UserPreferencesJson.Read((await StoredAsync()).PreferencesJson)
            .Should().Be(("en-US", "Europe/Paris", "EUR"));
    }

    // =========================================================================
    // Logging
    // =========================================================================

    [Fact]
    public async Task SyncingAndSaving_NeverLogADisplayName()
    {
        // Arrange
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);

        // Act
        await SignInAsync("Claim Name One");
        await SignInAsync("Claim Name Two");
        await CreateService().UpdateProfileAsync(UserId, Only(displayName: "Chosen Name"));

        // Assert
        var logged = string.Join(
            "\n",
            loggerMock.Invocations
                .Where(i => i.Method.Name == nameof(ILogger.Log))
                .Select(i => i.Arguments[2].ToString()));
        logged.Should().Contain(UserId.ToString());
        logged.Should().NotContain("Claim Name").And.NotContain("Chosen Name");
    }
}
