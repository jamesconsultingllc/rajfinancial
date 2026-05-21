using System.Diagnostics;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Middleware;

/// <summary>
///     Augments the ambient request context (<see cref="AmbientRequestContext" />)
///     with the function's route template and any allow-listed route values
///     extracted from the function trigger binding data, then retroactively
///     tags activities that started before the augmentation
///     (the function-invocation root and any earlier middleware activities).
/// </summary>
/// <remarks>
///     <para>
///         User-identity tags (<c>user.id</c>, <c>user.tenant_id</c>,
///         <c>user.role</c>) are owned by <see cref="AuthenticationMiddleware" />
///         which populates the ambient context after authentication succeeds.
///         This middleware adds only the route fields. Together,
///         <see cref="CrossCuttingActivityEnricher" /> (an
///         <see cref="System.Diagnostics.ActivityListener" /> registered at
///         host boot) tags every subsequently-started activity from the
///         <c>RajFinancial.*</c> source family with all five tags
///         automatically.
///     </para>
///     <para>
///         Runs <b>after</b> <see cref="AuthenticationMiddleware" /> and
///         <c>UserProfileProvisioningMiddleware</c> and <b>before</b>
///         <see cref="Authorization.AuthorizationMiddleware" /> so
///         authorization-related spans inherit the enriched ambient context.
///     </para>
///     <para>
///         The route-value allow-list mirrors the binding keys that Azure
///         Functions HTTP triggers actually populate from route templates such
///         as <c>assets/{id}</c>, <c>entities/{id}/roles/{roleId}</c>, and
///         <c>auth/clients/{id}</c>. Because the same binding key (<c>id</c>)
///         is reused across resources, dashboards must combine
///         <c>route.id</c> with <c>route.template</c> to disambiguate.
///     </para>
/// </remarks>
public sealed class TelemetryEnrichmentMiddleware : IFunctionsWorkerMiddleware
{
    private const string HttpTriggerBindingType = "httpTrigger";

    // Real Azure Functions HTTP triggers in this codebase use these binding
    // keys (derived from `{id}`, `{roleId}`, and `{userId}` in the route
    // templates declared on `[HttpTrigger]`). Earlier semantic names like
    // `assetId`/`entityId` never appear in the runtime BindingData and were a
    // source of silently-dropped tags.
    private static readonly string[] RouteValueAllowList =
    [
        "id",
        "roleId",
        "userId",
    ];

    /// <inheritdoc />
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var routeTemplate = ResolveRouteTemplate(context);
        // Route values are HTTP-trigger-only: the binding keys we allow-list
        // (`id`, `roleId`, `userId`) are populated by HTTP route templates
        // such as `assets/{id}`. Non-HTTP triggers (queue/timer/blob) can
        // happen to expose binding data with the same key names but those
        // values are not route parameters and tagging them as `route.id`
        // etc. would be misleading. `ResolveRouteTemplate` already returns
        // null for non-HTTP triggers, so we use it as the gate.
        var routeValues = routeTemplate is null ? null : ResolveRouteValues(context);

        using var _ = AmbientRequestContext.AugmentRoute(routeTemplate, routeValues);
        CrossCuttingActivityEnricher.EnrichAlreadyActiveAncestors();

        await next(context);
    }

    private static string? ResolveRouteTemplate(FunctionContext context)
    {
        var definition = SafeGetFunctionDefinition(context);
        if (definition is null)
            return null;

        var hasHttpTrigger = false;
        foreach (var binding in definition.InputBindings.Values)
        {
            if (string.Equals(binding.Type, HttpTriggerBindingType, StringComparison.OrdinalIgnoreCase))
            {
                hasHttpTrigger = true;
                break;
            }
        }

        if (!hasHttpTrigger)
            return null;

        // The Azure Functions worker SDK does not surface the route template
        // string on `BindingMetadata`. The function's name (set via
        // `[Function("GetAssetById")]`) is the next best stable identifier and
        // gives dashboards a 1:1 distinguisher per endpoint.
        var name = definition.Name;
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static IReadOnlyDictionary<string, string>? ResolveRouteValues(FunctionContext context)
    {
        var bindingContext = SafeGetBindingContext(context);
        if (bindingContext is null)
            return null;

        Dictionary<string, string>? values = null;
        foreach (var routeKey in RouteValueAllowList)
        {
            if (bindingContext.BindingData.TryGetValue(routeKey, out var value) && value is not null)
            {
                values ??= new Dictionary<string, string>(RouteValueAllowList.Length, StringComparer.Ordinal);
                values[routeKey] = value.ToString() ?? string.Empty;
            }
        }
        return values;
    }

    private static FunctionDefinition? SafeGetFunctionDefinition(FunctionContext context)
    {
        try
        {
            return context.FunctionDefinition;
        }
        catch
        {
            return null;
        }
    }

    private static BindingContext? SafeGetBindingContext(FunctionContext context)
    {
        try
        {
            return context.BindingContext;
        }
        catch
        {
            return null;
        }
    }
}
