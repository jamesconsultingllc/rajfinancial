using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Middleware.RateLimit;

/// <summary>
///     Default <see cref="IRateLimitPolicyResolver" /> — caches per function entry point.
/// </summary>
/// <remarks>
///     <para>
///         Method-level <see cref="RateLimitPolicyAttribute" /> wins over class-level. A method
///         with <see cref="RateLimitPolicyKind.Bypass" /> overrides any class-level policy.
///     </para>
///     <para>
///         If the method cannot be resolved (e.g., entry point string unparseable), this
///         resolver returns <see cref="RateLimitResolution.None" /> — failure to resolve must not
///         silently apply rate limiting to a previously-unprotected endpoint.
///     </para>
///     <para>
///         The <see cref="kindCache" /> stores only the <see cref="RateLimitPolicyKind" /> per
///         entry point; numeric limits and the caller's <see cref="SubscriptionTier" /> are read
///         at <see cref="Resolve" />-time so tier-aware policy selection does not need to fight
///         the cache.
///     </para>
/// </remarks>
internal sealed class DefaultRateLimitPolicyResolver(IOptionsMonitor<RateLimitOptions> optionsMonitor)
    : IRateLimitPolicyResolver
{
    private readonly ConcurrentDictionary<string, RateLimitPolicyKind> kindCache = new();
    private readonly ConcurrentDictionary<string, MethodInfo?> methodCache = new();

    public RateLimitResolution Resolve(FunctionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var options = optionsMonitor.CurrentValue;

        if (!options.Enabled)
            return RateLimitResolution.None;

        var entryPoint = context.FunctionDefinition.EntryPoint;
        if (string.IsNullOrEmpty(entryPoint))
            return RateLimitResolution.None;

        var assemblyPath = context.FunctionDefinition.PathToAssembly;
        var kind = kindCache.GetOrAdd(entryPoint, ep => ResolveKind(ep, assemblyPath));

        switch (kind)
        {
            case RateLimitPolicyKind.None:
                return RateLimitResolution.None;
            case RateLimitPolicyKind.Bypass:
                return RateLimitResolution.Bypass;
            case RateLimitPolicyKind.AiToolCalling:
                var tier = ResolveTier(context);
                var policyOpts = SelectTierPolicy(options, tier);
                return new RateLimitResolution(
                    new RateLimitPolicy(
                        RateLimitPolicyKind.AiToolCalling,
                        policyOpts.RequestsPerMinute,
                        policyOpts.RequestsPerHour,
                        policyOpts.FailureMode),
                    tier);
            default:
                return RateLimitResolution.None;
        }
    }

    private static SubscriptionTier ResolveTier(FunctionContext context)
    {
        // Missing/unknown tier degrades to Premium (most-permissive) — never silently downgrade.
        // Enum.IsDefined guards against `(SubscriptionTier)int` casts smuggled in via context.Items:
        // an out-of-range enum value would otherwise satisfy `raw is SubscriptionTier` and slip
        // past the closed-taxonomy contract.
        if (context.Items.TryGetValue(FunctionContextKeys.SubscriptionTier, out var raw)
            && raw is SubscriptionTier t
            && Enum.IsDefined(t))
        {
            return t;
        }
        return SubscriptionTier.Premium;
    }

    private static AiPolicyOptions SelectTierPolicy(RateLimitOptions options, SubscriptionTier tier)
    {
        if (options.AiTierPolicies.TryGetValue(tier, out var p) && p is not null)
            return p;

        // Validator guarantees a Premium entry exists when Enabled=true.
        return options.AiTierPolicies[SubscriptionTier.Premium];
    }

    private RateLimitPolicyKind ResolveKind(string entryPoint, string? assemblyPath)
    {
        var method = methodCache.GetOrAdd(entryPoint, ep => ResolveMethod(ep, assemblyPath));
        if (method is null)
            return RateLimitPolicyKind.None;

        var methodAttr = method.GetCustomAttribute<RateLimitPolicyAttribute>();
        if (methodAttr is not null)
            return methodAttr.Kind;

        var classAttr = method.DeclaringType?.GetCustomAttribute<RateLimitPolicyAttribute>();
        return classAttr?.Kind ?? RateLimitPolicyKind.None;
    }

    private static MethodInfo? ResolveMethod(string entryPoint, string? assemblyPath)
    {
        try
        {
            var lastDot = entryPoint.LastIndexOf('.');
            if (lastDot <= 0) return null;

            var typeName = entryPoint[..lastDot];
            var methodName = entryPoint[(lastDot + 1)..];

            var targetType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName))
                .FirstOrDefault(t => t is not null);

            if (targetType is null && !string.IsNullOrEmpty(assemblyPath))
            {
#pragma warning disable S3885
                var assembly = Assembly.LoadFrom(assemblyPath);
#pragma warning restore S3885
                targetType = assembly.GetType(typeName);
            }

            return targetType?.GetMethod(methodName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        }
        catch (System.Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            return null;
        }
    }
}
