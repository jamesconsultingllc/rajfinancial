using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Data;
using RajFinancial.Api.Observability;
using RajFinancial.Shared.Contracts.Auth;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Services.UserProfile;

/// <summary>
/// Manages local <see cref="UserProfile"/> shadow records that mirror
/// Microsoft Entra External ID users in the application database.
/// </summary>
/// <remarks>
/// <para>
/// <b>JIT Provisioning:</b> On first authenticated request, a local
/// <see cref="UserProfile"/> is created with the user's Entra Object ID
/// as the primary key. On subsequent requests, mutable claims (email, display name,
/// role) are synced and <c>LastLoginAt</c> is stamped.
/// </para>
/// <para>
/// <b>Display Name Ownership:</b> The token's name claim supplies the display name
/// until the user changes it; from then on the user's edit wins. A missing or blank
/// claim never replaces a stored name.
/// </para>
/// <para>
/// <b>Overlapping Requests:</b> <c>PreferencesJson</c> is a concurrency token. A write
/// made from a copy of the row whose preferences have since changed is refused, and is
/// decided again on the stored row.
/// </para>
/// <para>
/// <b>Role Priority:</b> When multiple role claims are present, the highest-priority
/// role wins: Administrator (0) &gt; Advisor (1) &gt; Client (2).
/// </para>
/// </remarks>
public partial class UserProfileService(
    ApplicationDbContext dbContext,
    ILogger<UserProfileService> logger) : IUserProfileService
{
    private const int MAX_SAVE_ATTEMPTS = 3;

    /// <inheritdoc/>
    public async Task<Shared.Entities.Users.UserProfile> EnsureProfileExistsAsync(
        Guid userId,
        string email,
        string? displayName,
        IReadOnlyList<string> roles,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = UserProfileTelemetry.ActivitySource.StartActivity(UserProfileTelemetry.ActivityEnsureProfileExistsService);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var profile = await dbContext.UserProfiles.FindAsync([userId], cancellationToken);
            var mappedRole = roles.MapHighestPriority();
            var now = DateTimeOffset.UtcNow;

            var created = false;
            if (profile is null)
            {
                (profile, created) = await JitProvisionAsync(userId, email, displayName, mappedRole, tenantId, now, cancellationToken);
            }

            if (!created)
            {
                await SyncClaimsAsync(profile, userId, email, displayName, mappedRole, now, cancellationToken);
            }

            return profile;
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            UserProfileTelemetry.EnsureDuration.Record(stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    private async Task<(Shared.Entities.Users.UserProfile Profile, bool Created)> JitProvisionAsync(
        Guid userId,
        string email,
        string? displayName,
        UserRole mappedRole,
        Guid? tenantId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var profile = new Shared.Entities.Users.UserProfile
        {
            Id = userId,
            Email = email,
            DisplayName = displayName ?? string.Empty,
            Role = mappedRole,
            TenantId = tenantId ?? Guid.Empty,
            CreatedAt = now,
            LastLoginAt = now
        };

        try
        {
            dbContext.UserProfiles.Add(profile);
            await dbContext.SaveChangesAsync(cancellationToken);

            LogJitProvisioned(userId, mappedRole);

            return (profile, true);
        }
        catch (DbUpdateException)
        {
            LogConcurrentJitDetected(userId);

            dbContext.Entry(profile).State = EntityState.Detached;
            var reloaded = await dbContext.UserProfiles.FindAsync([userId], cancellationToken);

            if (reloaded is null)
            {
                throw;
            }

            return (reloaded, false);
        }
    }

    private Task SyncClaimsAsync(
        Shared.Entities.Users.UserProfile profile,
        Guid userId,
        string email,
        string? displayName,
        UserRole mappedRole,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        SaveOverLatestAsync(
            profile,
            () => ApplyClaims(profile, userId, email, displayName, mappedRole, now),
            cancellationToken);

    private void ApplyClaims(
        Shared.Entities.Users.UserProfile profile,
        Guid userId,
        string email,
        string? displayName,
        UserRole mappedRole,
        DateTimeOffset now)
    {
        var changed = false;

        if (!string.Equals(profile.Email, email, StringComparison.Ordinal))
        {
            LogSyncingEmail(userId);
            profile.Email = email;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(displayName)
            && !string.Equals(profile.DisplayName, displayName, StringComparison.Ordinal)
            && !UserPreferencesJson.IsDisplayNameSetByUser(profile.PreferencesJson))
        {
            LogSyncingDisplayName(userId);
            profile.DisplayName = displayName;
            changed = true;
        }

        if (profile.Role != mappedRole)
        {
            LogSyncingRole(userId, profile.Role, mappedRole);
            profile.Role = mappedRole;
            changed = true;
        }

        profile.LastLoginAt = now;

        if (changed)
        {
            profile.UpdatedAt = now;
        }
    }

    /// <summary>
    /// Applies changes to the profile and saves them. When another request has changed the
    /// preferences since they were read, the row is read again and the changes reapplied.
    /// </summary>
    private async Task SaveOverLatestAsync(
        Shared.Entities.Users.UserProfile profile,
        Action apply,
        CancellationToken cancellationToken)
    {
        var attempt = 1;
        while (true)
        {
            apply();

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MAX_SAVE_ATTEMPTS)
            {
                attempt++;
                await dbContext.Entry(profile).ReloadAsync(cancellationToken);
            }
        }
    }

    /// <inheritdoc/>
    public async Task<Shared.Entities.Users.UserProfile?> GetByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        using var activity = UserProfileTelemetry.ActivitySource.StartActivity(UserProfileTelemetry.ActivityGetById);

        try
        {
            return await dbContext.UserProfiles.FindAsync([userId], cancellationToken);
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<Shared.Entities.Users.UserProfile?> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        using var activity = UserProfileTelemetry.ActivitySource.StartActivity(UserProfileTelemetry.ActivityUpdateProfile);

        try
        {
            var profile = await dbContext.UserProfiles.FindAsync([userId], cancellationToken);

            if (profile is null)
            {
                LogProfileNotFoundForUpdate(userId);
                return null;
            }

            await SaveOverLatestAsync(
                profile,
                () =>
                {
                    // The name is the user's own only once they send one that differs from the stored one.
                    var displayName = request.DisplayName ?? profile.DisplayName;
                    var displayNameSetByUser =
                        UserPreferencesJson.IsDisplayNameSetByUser(profile.PreferencesJson)
                        || !string.Equals(profile.DisplayName, displayName, StringComparison.Ordinal);

                    profile.DisplayName = displayName;
                    profile.PreferencesJson = UserPreferencesJson.Merge(
                        profile.PreferencesJson, request, displayNameSetByUser);
                    profile.UpdatedAt = DateTimeOffset.UtcNow;
                },
                cancellationToken);

            LogProfileUpdated(userId);

            return profile;
        }
        catch (Exception ex)
        {
            activity?.RecordExceptionOutcome(ex);
            throw;
        }
    }

    // =========================================================================
    // Source-generated logging (EventId 4000-4999)
    // =========================================================================

    [LoggerMessage(
        EventId = 4001,
        Level = LogLevel.Information,
        Message = "JIT provisioned UserProfile for {UserId} with role {Role}")]
    private partial void LogJitProvisioned(Guid userId, UserRole role);

    [LoggerMessage(
        EventId = 4002,
        Level = LogLevel.Information,
        Message = "Concurrent JIT provisioning detected for {UserId}; reloading existing profile")]
    private partial void LogConcurrentJitDetected(Guid userId);

    [LoggerMessage(
        EventId = 4003,
        Level = LogLevel.Information,
        Message = "Syncing email for {UserId}")]
    private partial void LogSyncingEmail(Guid userId);

    [LoggerMessage(
        EventId = 4004,
        Level = LogLevel.Information,
        Message = "Syncing display name for {UserId}")]
    private partial void LogSyncingDisplayName(Guid userId);

    [LoggerMessage(
        EventId = 4005,
        Level = LogLevel.Information,
        Message = "Syncing role for {UserId}: {OldRole} -> {NewRole}")]
    private partial void LogSyncingRole(Guid userId, UserRole oldRole, UserRole newRole);

    [LoggerMessage(
        EventId = 4010,
        Level = LogLevel.Warning,
        Message = "UpdateProfile: profile not found for user {UserId}")]
    private partial void LogProfileNotFoundForUpdate(Guid userId);

    [LoggerMessage(
        EventId = 4011,
        Level = LogLevel.Information,
        Message = "Updated profile for user {UserId}")]
    private partial void LogProfileUpdated(Guid userId);
}
