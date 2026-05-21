using System.Collections.ObjectModel;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Ambient (AsyncLocal) carrier for cross-cutting telemetry tags
///     (<c>user.id</c>, <c>user.tenant_id</c>, <c>user.role</c>,
///     <c>route.template</c>, <c>route.&lt;key&gt;</c>) consumed by
///     <see cref="CrossCuttingActivityEnricher" />.
/// </summary>
/// <remarks>
///     <para>
///         Populated by middleware (<c>AuthenticationMiddleware</c> for the
///         user fields, <c>TelemetryEnrichmentMiddleware</c> for route fields)
///         and read by the registered <see cref="System.Diagnostics.ActivityListener" />
///         on every <c>ActivityStarted</c> for activities from the
///         <c>RajFinancial.*</c> <see cref="System.Diagnostics.ActivitySource" /> family.
///     </para>
///     <para>
///         Use <see cref="Push" /> with a <c>using</c> declaration to install a
///         scope-bounded value; on disposal the previous value (typically
///         <see langword="null" />) is restored. Scopes can be nested and
///         augmented via <see cref="Augment" />.
///     </para>
/// </remarks>
internal static class AmbientRequestContext
{
    private static readonly AsyncLocal<AmbientRequestContextValue?> Holder = new();

    /// <summary>The current ambient request context, or <see langword="null" /> if none is set.</summary>
    internal static AmbientRequestContextValue? Current => Holder.Value;

    /// <summary>
    ///     Installs <paramref name="value" /> as the ambient context for the
    ///     duration of the returned <see cref="IDisposable" /> scope.
    /// </summary>
    internal static IDisposable Push(AmbientRequestContextValue value)
    {
        var prior = Holder.Value;
        Holder.Value = value;
        return new Scope(prior);
    }

    /// <summary>
    ///     Pushes a new ambient value derived from <see cref="Current" /> with
    ///     the given route fields applied. Preserves user fields if already set.
    /// </summary>
    internal static IDisposable AugmentRoute(string? routeTemplate, IReadOnlyDictionary<string, string>? routeValues)
    {
        var current = Holder.Value ?? AmbientRequestContextValue.Empty;
        var augmented = current with
        {
            RouteTemplate = routeTemplate ?? current.RouteTemplate,
            RouteValues = routeValues ?? current.RouteValues,
        };
        return Push(augmented);
    }

    private sealed class Scope(AmbientRequestContextValue? prior) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Holder.Value = prior;
        }
    }
}

/// <summary>
///     Immutable snapshot of cross-cutting tags available for an in-flight
///     request. Any field may be <see langword="null" /> if not yet populated
///     (for example, route fields are unknown until
///     <c>TelemetryEnrichmentMiddleware</c> runs).
/// </summary>
internal sealed record AmbientRequestContextValue(
    Guid? UserId,
    Guid? TenantId,
    string? UserRole,
    string? RouteTemplate,
    IReadOnlyDictionary<string, string>? RouteValues)
{
    internal static readonly AmbientRequestContextValue Empty = new(
        UserId: null,
        TenantId: null,
        UserRole: null,
        RouteTemplate: null,
        RouteValues: null);

    internal static readonly IReadOnlyDictionary<string, string> EmptyRouteValues =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
}
