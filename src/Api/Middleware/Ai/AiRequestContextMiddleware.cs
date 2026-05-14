using System.Diagnostics;
using System.Security.Claims;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Middleware.Ai;

/// <summary>
/// Functions middleware that publishes the per-request AI context onto the
/// singleton <see cref="IAiRequestContextAccessor"/> so AI
/// <see cref="Microsoft.Extensions.AI.IChatClient"/> decorators and tools can
/// read identity + request scope without coupling to <see cref="FunctionContext"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Single source of truth (B2 v5).</b> Replaces <c>AiInvocationContextMiddleware</c>,
/// which populated a <i>scoped</i> <c>IAiToolInvocationContext</c> that AI decorators
/// (singletons) could not reach. The accessor is a singleton with an
/// <see cref="System.Threading.AsyncLocal{T}"/>-backed value that BOTH
/// decorators (read directly from the accessor) and tools (resolve via
/// <c>args.Services.GetRequiredService&lt;IAiRequestContextAccessor&gt;()</c>
/// after the <c>FunctionInvoker</c> hook in <c>ChatClientFactory</c> wires
/// <c>args.Services</c> to <see cref="AiRequestContext.RequestScope"/>) consume.
/// </para>
/// <para>
/// <b>Ordering.</b> Must run AFTER <c>AuthenticationMiddleware</c> (so the
/// principal is hydrated into <c>FunctionContext.Items</c>) and BEFORE any AI
/// endpoint that resolves <c>IChatClient</c>. Anonymous requests are skipped —
/// AI endpoints gate on <c>[RequireRole]</c>, so unauthenticated callers never
/// reach a tool/decorator that needs the accessor.
/// </para>
/// <para>
/// <b>Restore semantics.</b> Uses <c>try/finally</c> with a captured previous
/// value so nested or interleaved request ExecutionContexts do not leak state
/// across the host's invocation pipeline. A naive "set then clear" would race
/// when an unrelated continuation captured the AsyncLocal mid-request.
/// </para>
/// </remarks>
public sealed class AiRequestContextMiddleware : IFunctionsWorkerMiddleware
{
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var accessor = context.InstanceServices.GetRequiredService<IAiRequestContextAccessor>();
        var previous = accessor.Current;
        var snapshot = TryBuildSnapshot(context);
        // Round-14: ALWAYS publish the snapshot (including the null case for
        // anonymous / non-AI / claims-missing invocations), not just when
        // non-null. The accessor is backed by AsyncLocal<T> on a singleton,
        // so a continuation from an earlier authenticated AI request can
        // leave its context attached to this ExecutionContext; without an
        // explicit overwrite, this invocation would observe stale state.
        // The `previous` capture + finally restore still keeps nested /
        // interleaved invocations isolated from each other.
        accessor.Current = snapshot;

        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            accessor.Current = previous;
        }
    }

    private static AiRequestContext? TryBuildSnapshot(FunctionContext context)
    {
        if (!context.Items.TryGetValue(FunctionContextKeys.ClaimsPrincipal, out var principalObj)
            || principalObj is not ClaimsPrincipal principal)
        {
            return null;
        }

        // Mirror AuthenticationMiddleware.GetUserId: canonical identity is the
        // Entra object id (oid). Hashing any other claim here would diverge
        // from CallerSubjectHash used elsewhere and break correlation.
        var subject = principal.FindFirstValue(JwtClaimNames.ObjectIdLongForm)
            ?? principal.FindFirstValue(JwtClaimNames.Oid);

        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        return new AiRequestContext(
            principal,
            CallerSubjectHasher.Hash(subject),
            Activity.Current,
            context.InstanceServices);
    }
}
