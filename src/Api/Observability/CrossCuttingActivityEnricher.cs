using System.Diagnostics;

namespace RajFinancial.Api.Observability;

/// <summary>
///     Single owner of the cross-cutting telemetry tags
///     (<c>user.id</c>, <c>user.tenant_id</c>, <c>user.role</c>,
///     <c>route.template</c>, <c>route.&lt;key&gt;</c>) for every activity
///     produced by the <c>RajFinancial.*</c> <see cref="ActivitySource" />
///     family.
/// </summary>
/// <remarks>
///     <para>
///         Registers a single process-wide <see cref="ActivityListener" /> that
///         fires on <see cref="ActivityListener.ActivityStarted" /> and reads
///         the ambient <see cref="AmbientRequestContext" /> to apply tags.
///         OpenTelemetry's tag model is per-span: child activities do
///         <b>not</b> inherit parent tags. The listener guarantees every new
///         activity from a domain source receives the tags as soon as it
///         starts, without callers having to set them manually.
///     </para>
///     <para>
///         Activities created <i>before</i> the ambient context is populated
///         (the function-invocation root activity, the
///         <c>Auth.Authenticate</c> middleware activity opened before auth
///         completes) are tagged via <see cref="EnrichAlreadyActiveAncestors" />
///         which walks <see cref="Activity.Current" /> up to the root and
///         applies the tags retroactively. After this call, all subsequently
///         started child activities will receive the tags via the listener.
///     </para>
///     <para>
///         The listener does not vote on sampling. It only observes activities
///         the configured tracer chose to record.
///     </para>
/// </remarks>
internal static class CrossCuttingActivityEnricher
{
    internal const string TagUserId = "user.id";
    internal const string TagUserTenantId = "user.tenant_id";
    internal const string TagUserRole = "user.role";
    internal const string TagRouteTemplate = "route.template";
    internal const string RouteTagPrefix = "route.";

    private const string DomainSourcePrefix = "RajFinancial.";

    private static int _registered;
    private static int _listenersAttached;

    /// <summary>
    ///     Number of <see cref="ActivityListener" /> instances this class has
    ///     successfully attached to <see cref="ActivitySource" />. Exposed for
    ///     architecture / unit tests to verify <see cref="Register" /> idempotency.
    ///     Production code MUST NOT read this.
    /// </summary>
    internal static int ListenersAttached => Volatile.Read(ref _listenersAttached);

    /// <summary>
    ///     Registers the process-wide <see cref="ActivityListener" />. Idempotent —
    ///     subsequent calls are no-ops. Safe to call from <c>Program.cs</c> at
    ///     host boot before any middleware runs.
    /// </summary>
    internal static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;

        ActivitySource.AddActivityListener(new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith(DomainSourcePrefix, StringComparison.Ordinal),
            ActivityStarted = EnrichActivity,
        });
        Interlocked.Increment(ref _listenersAttached);
    }

    /// <summary>
    ///     Walks <see cref="Activity.Current" /> up to the root and applies the
    ///     ambient tags to each ancestor. Used by middleware after populating
    ///     <see cref="AmbientRequestContext" /> to retroactively tag activities
    ///     that started before the context was known (invocation root, auth
    ///     middleware activity).
    /// </summary>
    /// <remarks>
    ///     <see cref="Activity.SetTag" /> replaces the value for an existing
    ///     key, so re-applying a tag with the same value is idempotent. If
    ///     an ancestor already had a different value for one of the
    ///     cross-cutting keys it would be overwritten — but in practice the
    ///     ambient context is the single source of truth for these keys
    ///     and no other code path sets them, so re-tagging is cheap and safe.
    /// </remarks>
    internal static void EnrichAlreadyActiveAncestors()
    {
        var ctx = AmbientRequestContext.Current;
        if (ctx is null) return;

        for (var activity = Activity.Current; activity is not null; activity = activity.Parent)
        {
            ApplyTags(activity, ctx);
        }
    }

    /// <summary>Applies current tags to one span, including spans that defer enrichment until success.</summary>
    internal static void EnrichActivity(Activity activity)
    {
        var ctx = AmbientRequestContext.Current;
        if (ctx is null) return;
        ApplyTags(activity, ctx);
    }

    private static void ApplyTags(Activity activity, AmbientRequestContextValue ctx)
    {
        if (ctx.UserId is { } uid)
            activity.SetTag(TagUserId, uid.ToString());
        if (ctx.TenantId is { } tid)
            activity.SetTag(TagUserTenantId, tid.ToString());
        if (!string.IsNullOrEmpty(ctx.UserRole))
            activity.SetTag(TagUserRole, ctx.UserRole);
        if (!string.IsNullOrEmpty(ctx.RouteTemplate))
            activity.SetTag(TagRouteTemplate, ctx.RouteTemplate);
        if (ctx.RouteValues is not null)
        {
            foreach (var kv in ctx.RouteValues)
                activity.SetTag(RouteTagPrefix + kv.Key, kv.Value);
        }
    }
}
