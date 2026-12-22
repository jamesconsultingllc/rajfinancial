using System.Reflection;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.RateLimit;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// Middleware-domain [LoggerMessage] EventId invariants for the rate-limit
// block (AB#676), from AGENTS.md §Observability → Reserved Domain Names
// (Middleware 5000–5999 and the rate-limit 5100–5199 reservation note below
// the table).
// ----------------------------------------------------------------------------
// 1. EventIds in the rate-limit block 5100–5199 must be unique across the API
//    assembly, so an Application Insights query by EventId identifies exactly
//    one log site. Same shape as
//    AiSafetyArchitectureTests.Ai_domain_LoggerMessage_EventIds_must_be_unique.
// 2. Only types in the rate-limit namespaces may log with an EventId in that
//    block.
// ============================================================================
public class MiddlewareEventIdInvariantsTests
{
    private static readonly Assembly ApiAssembly = typeof(RateLimitMiddleware).Assembly;

    private const int RateLimitRangeStart = 5100;
    private const int RateLimitRangeEnd = 5199;

    private static readonly string[] RateLimitNamespaces =
    [
        "RajFinancial.Api.Middleware.RateLimit",
        "RajFinancial.Api.Services.RateLimit",
        "RajFinancial.Api.Functions.RateLimit",
    ];

    [Fact]
    public void RateLimit_EventId_block_must_be_unique()
    {
        var sites = LoggerMessageSitesInRange(RateLimitRangeStart, RateLimitRangeEnd);

        sites.Should().NotBeEmpty(
            "rate-limit logging must declare EventIds in {0}–{1}; an empty set means the scan is broken",
            RateLimitRangeStart,
            RateLimitRangeEnd);

        var duplicates = sites
            .GroupBy(s => s.EventId)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} -> {string.Join(", ", g.Select(s => s.Location))}")
            .ToList();

        duplicates.Should().BeEmpty(
            "EventIds in the rate-limit block ({0}–{1}) must be unique so each EventId maps to one log site. Duplicates: {2}",
            RateLimitRangeStart,
            RateLimitRangeEnd,
            string.Join(" | ", duplicates));
    }

    [Fact]
    public void RateLimit_EventId_block_must_only_be_used_by_rate_limit_types()
    {
        var sites = LoggerMessageSitesInRange(RateLimitRangeStart, RateLimitRangeEnd);

        sites.Should().NotBeEmpty(
            "rate-limit logging must declare EventIds in {0}–{1}; an empty set means the scan is broken",
            RateLimitRangeStart,
            RateLimitRangeEnd);

        var intruders = sites
            .Where(s => !IsRateLimitNamespace(s.Namespace))
            .Select(s => $"{s.EventId} -> {s.Location}")
            .ToList();

        intruders.Should().BeEmpty(
            "EventIds {0}–{1} are reserved for rate-limit observability (namespaces {2}). Intruders: {3}",
            RateLimitRangeStart,
            RateLimitRangeEnd,
            string.Join(", ", RateLimitNamespaces),
            string.Join(" | ", intruders));
    }

    private static bool IsRateLimitNamespace(string? ns) =>
        ns is not null
        && RateLimitNamespaces.Any(prefix =>
            ns.Equals(prefix, StringComparison.Ordinal)
            || ns.StartsWith(prefix + ".", StringComparison.Ordinal));

    private static List<LoggerMessageSite> LoggerMessageSitesInRange(int start, int end) =>
        ApiAssembly.GetTypes()
            .SelectMany(t => t.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Select(m => (Method: m, Attr: m.GetCustomAttribute<LoggerMessageAttribute>()))
            .Where(x => x.Attr is not null && x.Attr.EventId >= start && x.Attr.EventId <= end)
            .Select(x => new LoggerMessageSite(
                x.Attr!.EventId,
                x.Method.DeclaringType?.Namespace,
                $"{x.Method.DeclaringType?.FullName}.{x.Method.Name}"))
            .ToList();

    private sealed record LoggerMessageSite(int EventId, string? Namespace, string Location);
}
