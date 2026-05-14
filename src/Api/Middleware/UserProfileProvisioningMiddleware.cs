using System.Diagnostics;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Services.UserProfile;
using RajFinancial.Shared.Entities.Users;
using SysException = System.Exception;

namespace RajFinancial.Api.Middleware;

/// <summary>
/// Middleware that ensures an authenticated user has a local
/// <see cref="UserProfile"/> record in the database.
/// </summary>
/// <remarks>
/// <para>
/// <b>JIT (Just-In-Time) Provisioning:</b> On the first authenticated request a
/// new <c>UserProfile</c> row is inserted. On subsequent requests the mutable
/// claim data (email, display name, role) is synced and <c>LastLoginAt</c> is
/// stamped.
/// </para>
/// <para>
/// This middleware must execute <b>after</b> <see cref="AuthenticationMiddleware"/>
/// (so claim-based context items are available) and <b>before</b>
/// <see cref="Authorization.AuthorizationMiddleware"/> (so authorization can rely on the
/// persisted profile).
/// </para>
/// <para>
/// Provisioning failures are swallowed and logged as warnings so they never block
/// the request pipeline.
/// </para>
/// </remarks>
public partial class UserProfileProvisioningMiddleware(
    ILogger<UserProfileProvisioningMiddleware> logger) : IFunctionsWorkerMiddleware
{
    /// <inheritdoc/>
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        using var activity = MiddlewareTelemetry.StartActivity(MiddlewareTelemetry.ActivityUserProfileProvisioning);
        activity?.SetTag(MiddlewareTelemetry.MiddlewareNameTag, nameof(UserProfileProvisioningMiddleware));
        activity?.SetTag(MiddlewareTelemetry.CodeFunctionTag, context.FunctionDefinition.Name);

        var sw = Stopwatch.StartNew();
        try
        {
            if (context.IsAuthenticated())
            {
                var userIdGuid = context.GetUserIdAsGuid();

                if (userIdGuid.HasValue)
                {
                    activity?.SetTag("user.id", userIdGuid.Value.ToString());

                    var email = context.GetUserEmail() ?? string.Empty;
                    var displayName = context.GetUserName();
                    var roles = context.GetUserRoles();

                    var profileService = context.InstanceServices
                        .GetRequiredService<IUserProfileService>();

                    try
                    {
                        var profile = await profileService.EnsureProfileExistsAsync(
                            userIdGuid.Value,
                            email,
                            displayName,
                            roles,
                            tenantId: context.GetTenantId(),
                            cancellationToken: context.CancellationToken);

                        // Surface the caller's SubscriptionTier into FunctionContext.Items
                        // so DefaultRateLimitPolicyResolver can pick the per-tier rate-limit
                        // policy without an extra DB round-trip. Provisioning runs before
                        // RateLimit in the pipeline (see Program.cs middleware order).
                        if (profile is not null)
                        {
                            context.Items[FunctionContextKeys.SubscriptionTier] = profile.SubscriptionTier;
                        }

                        // Auto-provision the user's Personal entity.
                        // Always called (not just for "new" profiles) so the system self-heals
                        // if the Personal entity is ever missing. The service is idempotent —
                        // a single indexed lookup on (UserId, Type=Personal) and returns fast
                        // when the entity already exists.
                        var entityService = context.InstanceServices
                            .GetRequiredService<IEntityService>();

                        await entityService.EnsurePersonalEntityAsync(userIdGuid.Value);
                    }
                    catch (SysException ex) when (!IsCriticalException(ex))
                    {
                        // Non-critical provisioning failure: record, log, continue pipeline.
                        MiddlewareTelemetry.RecordException(nameof(UserProfileProvisioningMiddleware), ex.GetType().Name, 0);
                        activity?.SetTag(MiddlewareTelemetry.ExceptionTypeTag, ex.GetType().Name);
                        LogProvisioningFailed(ex, context.InvocationId);
                    }
                }
            }

            await next(context);
        }
        catch (SysException ex) when (IsCriticalException(ex))
        {
            // Critical failure (cancellation, OOM, etc.) OR an exception bubbling up
            // from the downstream pipeline. Record and re-throw — ExceptionMiddleware
            // will classify the invocation span and format the response.
            MiddlewareTelemetry.RecordException(nameof(UserProfileProvisioningMiddleware), ex.GetType().Name, 0);
            activity?.SetTag(MiddlewareTelemetry.ExceptionTypeTag, ex.GetType().Name);
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
        finally
        {
            sw.Stop();
            MiddlewareTelemetry.RecordDuration(nameof(UserProfileProvisioningMiddleware), sw.Elapsed.TotalMilliseconds);
        }
    }

    [LoggerMessage(EventId = 5100, Level = LogLevel.Warning,
        Message = "UserProfile provisioning failed for request {InvocationId}; continuing pipeline")]
    private partial void LogProvisioningFailed(SysException ex, string invocationId);

    /// <summary>
    /// Returns <c>true</c> for fatal/system exceptions that must never be swallowed.
    /// </summary>
    private static bool IsCriticalException(SysException ex)
    {
        return ex is OutOfMemoryException
            or StackOverflowException
            or OperationCanceledException
            or ThreadAbortException
            or CannotUnloadAppDomainException
            or ThreadInterruptedException
            or ThreadStartException;
    }
}
