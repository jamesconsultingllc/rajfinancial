using System.Diagnostics;
using System.Security.Claims;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Middleware.Ai;

/// <summary>
/// Functions middleware that hydrates the per-request scoped
/// <see cref="IAiToolInvocationContext"/> from the
/// <see cref="ClaimsPrincipal"/> already produced by
/// <c>AuthenticationMiddleware</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a dedicated middleware?</b> The chat client and its function-invocation
/// pipeline are constructed once at host start as singletons, so every
/// <see cref="Microsoft.Extensions.AI.AIFunction"/> wrapper is shared across
/// requests. Per-request data (the principal) reaches the wrapper through this
/// scoped service. Populating it in middleware (instead of inside the function
/// endpoint that calls the chat client) means a function author cannot forget to
/// wire the principal through.
/// </para>
/// <para>
/// <b>Ordering.</b> Must run AFTER <c>AuthenticationMiddleware</c> (so
/// <see cref="FunctionContextKeys.ClaimsPrincipal"/> is populated) and BEFORE
/// any AI endpoint that resolves <see cref="Microsoft.Extensions.AI.IChatClient"/>.
/// Anonymous (unauthenticated) requests are skipped — AI endpoints themselves
/// gate on <c>[RequireRole]</c>, so unauthenticated requests never reach a tool
/// invocation that would read the context.
/// </para>
/// <para>
/// <b>Failure mode.</b> If the principal claim is present but missing a subject,
/// the middleware does NOT throw — it simply leaves the context unpopulated.
/// Tools that read the context will throw, surfacing a precise error at the
/// boundary that requires identity rather than corrupting telemetry with a
/// half-populated context. The one exception is a missing
/// <see cref="IAiToolInvocationContext"/> DI registration: that is a host-wiring
/// bug (not a runtime condition), so we resolve via
/// <see cref="ServiceProviderServiceExtensions.GetRequiredService{T}"/> and let
/// the DI failure surface at the middleware boundary instead of several layers
/// deeper in the chat pipeline.
/// </para>
/// </remarks>
public sealed class AiInvocationContextMiddleware : IFunctionsWorkerMiddleware
{
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        TryPopulate(context);
        await next(context).ConfigureAwait(false);
    }

    private static void TryPopulate(FunctionContext context)
    {
        if (!context.Items.TryGetValue(FunctionContextKeys.ClaimsPrincipal, out var principalObj)
            || principalObj is not ClaimsPrincipal principal)
        {
            return;
        }

        // Mirror AuthenticationMiddleware.GetUserId: the canonical user identity is
        // the Entra object id (oid). Hashing any other claim (NameIdentifier/sub)
        // would produce a different CallerSubjectHash than the rest of the auth
        // pipeline and break correlation across logs/traces.
        var subject = principal.FindFirstValue(JwtClaimNames.ObjectIdLongForm)
            ?? principal.FindFirstValue(JwtClaimNames.Oid);

        if (string.IsNullOrWhiteSpace(subject))
        {
            return;
        }

        // Resolve via the function execution scope so the lifetime of the populated context
        // exactly matches the request scope. context.InstanceServices is per-invocation.
        // Use GetRequiredService here: by the time we reach this line we have an authenticated
        // principal with a subject, so a missing IAiToolInvocationContext registration is a
        // host-wiring bug, not a runtime condition. Failing loud at the middleware boundary
        // points at Program.cs DI registration instead of surfacing as a confusing tool-side
        // error several layers deeper in the chat pipeline.
        var contextService = context.InstanceServices.GetRequiredService<IAiToolInvocationContext>();
        if (contextService.IsPopulated)
        {
            return;
        }

        contextService.Populate(
            principal,
            CallerSubjectHasher.Hash(subject),
            Activity.Current);
    }
}
