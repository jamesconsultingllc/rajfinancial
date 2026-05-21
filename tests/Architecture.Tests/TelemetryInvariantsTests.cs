using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Enforces the telemetry-layering contract documented in
/// <c>AGENTS.md → Observability</c> and <c>docs/patterns/service-function-pattern.md §3.1</c>:
///
/// <list type="bullet">
///   <item>Cross-cutting tags (<c>user.id</c>, <c>user.tenant_id</c>, <c>user.role</c>,
///         <c>route.template</c>) are owned by <c>CrossCuttingActivityEnricher</c>
///         (an <c>ActivityListener</c>) which reads <c>AmbientRequestContext</c>
///         populated by middleware. No other file under <c>src/Api/</c> may declare
///         a constant with one of these literal values, pass these literals to
///         <c>SetTag</c>, or pass the enricher's tag-name constants to <c>SetTag</c>.</item>
///   <item>The only allow-listed site is the enricher itself (which declares and
///         applies the tag names).</item>
/// </list>
/// </summary>
public class TelemetryInvariantsTests
{
    private static readonly string[] ForbiddenTagValues =
    [
        "user.id",
        "user.tenant_id",
        "user.role",
        "route.template",
        // Route-value tags applied by CrossCuttingActivityEnricher from the
        // ambient RouteValues dictionary. The allow-listed binding keys are
        // declared in TelemetryEnrichmentMiddleware.RouteValueAllowList; the
        // listener prefixes them with `route.` before tagging. Manual
        // SetTag("route.id", ...) etc. in Functions/Services bypasses the
        // ambient pipeline and breaks dashboards that expect a single owner
        // for these keys.
        "route.id",
        "route.roleId",
        "route.userId",
    ];

    // Identifier names of the cross-cutting tag constants exported from
    // CrossCuttingActivityEnricher. Any SetTag call whose first argument
    // resolves to one of these (e.g.,
    // `SetTag(CrossCuttingActivityEnricher.TagUserId, ...)`) must be flagged
    // in the same way as a direct string literal — both forms violate the
    // listener-ownership contract.
    private static readonly string[] ForbiddenEnricherTagConstNames =
    [
        "TagUserId",
        "TagUserTenantId",
        "TagUserRole",
        "TagRouteTemplate",
    ];

    // Files under src/Api/ that are legitimately allowed to mention the
    // forbidden tag values.
    private static readonly string[] AllowedFileSuffixes =
    [
        "Observability/CrossCuttingActivityEnricher.cs",
    ];

    [Fact]
    public void ApiCode_ShouldNotSetCrossCuttingTelemetryTags()
    {
        var apiRoot = GetApiRoot();
        var violations = new List<string>();

        // Scan every C# file under src/Api/ (minus generated/obj/bin) so the
        // contract really is "no other file under src/Api/ may pass these
        // literals to SetTag" — not just the three folders we used to scan.
        var filesToScan = EnumerateApiCsFiles(apiRoot)
            .Where(f => !AllowedFileSuffixes.Any(suffix => Normalize(f).EndsWith(suffix, StringComparison.Ordinal)))
            .ToList();

        foreach (var file in filesToScan)
        {
            var content = File.ReadAllText(file);
            var rel = Path.GetRelativePath(GetRepoRoot(), file);

            // 1. Direct literal usage in SetTag(...).
            foreach (var tag in ForbiddenTagValues)
            {
                if (Regex.IsMatch(content, $@"SetTag\(\s*""{Regex.Escape(tag)}"""))
                {
                    violations.Add($"{rel}: SetTag uses forbidden literal \"{tag}\"");
                }
            }

            // 2. Indirect reference through the enricher's tag constants
            //    (e.g., `SetTag(CrossCuttingActivityEnricher.TagUserId, ...)`).
            //    The qualifier is anchored to `CrossCuttingActivityEnricher.`
            //    (optionally prefixed by its namespace) so an unrelated
            //    `OtherClass.TagUserId` constant cannot accidentally match.
            //
            //    Bare-identifier usage via `using static
            //    RajFinancial.Api.Observability.CrossCuttingActivityEnricher`
            //    is also forbidden — detected by combining the `using static`
            //    import with a bare `SetTag(TagUserId, …)` call site.
            var hasUsingStatic = Regex.IsMatch(
                content,
                @"using\s+static\s+(?:[A-Za-z_][\w]*\.)*CrossCuttingActivityEnricher\s*;");

            foreach (var name in ForbiddenEnricherTagConstNames)
            {
                var qualifiedPattern =
                    $@"SetTag\(\s*(?:[A-Za-z_][\w]*\.)*CrossCuttingActivityEnricher\.{Regex.Escape(name)}\b";
                if (Regex.IsMatch(content, qualifiedPattern))
                {
                    violations.Add($"{rel}: SetTag passes CrossCuttingActivityEnricher.{name} (use ambient context instead)");
                    continue;
                }

                if (hasUsingStatic)
                {
                    var barePattern = $@"SetTag\(\s*{Regex.Escape(name)}\b";
                    if (Regex.IsMatch(content, barePattern))
                    {
                        violations.Add($"{rel}: SetTag passes {name} via `using static CrossCuttingActivityEnricher` (use ambient context instead)");
                    }
                }
            }
        }

        violations.Should().BeEmpty(
            "No file under src/Api/ (other than CrossCuttingActivityEnricher) may set cross-cutting " +
            "telemetry tags directly — they are applied automatically by CrossCuttingActivityEnricher. Violations:\n" +
            string.Join("\n", violations));
    }

    [Fact]
    public void TelemetryHelpers_ShouldNotDeclareForbiddenTagConstants()
    {
        var apiRoot = GetApiRoot();
        var violations = new List<string>();

        // Pattern matches a constant string declaration whose literal value is one of the
        // forbidden cross-cutting tag names (any access modifier, any identifier).
        var forbiddenAlternation = string.Join("|", ForbiddenTagValues.Select(Regex.Escape));
        var constDeclPattern = new Regex(
            $@"const\s+string\s+\w+\s*=\s*""(?<value>{forbiddenAlternation})""",
            RegexOptions.Compiled);

        foreach (var file in EnumerateApiCsFiles(apiRoot))
        {
            if (AllowedFileSuffixes.Any(suffix => Normalize(file).EndsWith(suffix, StringComparison.Ordinal)))
                continue;

            var content = File.ReadAllText(file);
            foreach (Match match in constDeclPattern.Matches(content))
            {
                var rel = Path.GetRelativePath(GetRepoRoot(), file);
                violations.Add($"{rel}: declares forbidden tag constant with value \"{match.Groups["value"].Value}\"");
            }
        }

        violations.Should().BeEmpty(
            "Cross-cutting tag values (user.id, user.tenant_id, user.role, route.template, " +
            "route.id, route.roleId, route.userId) " +
            "must only be declared in CrossCuttingActivityEnricher. " +
            "Declaring them anywhere else invites duplicate tagging. Violations:\n" +
            string.Join("\n", violations));
    }

    private static IEnumerable<string> EnumerateApiCsFiles(string apiRoot) =>
        Directory.EnumerateFiles(apiRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !ContainsSegment(f, "obj") &&
                        !ContainsSegment(f, "bin") &&
                        !f.EndsWith(".g.cs", StringComparison.Ordinal) &&
                        !f.EndsWith(".feature.cs", StringComparison.Ordinal));

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static bool ContainsSegment(string path, string segment) =>
        Normalize(path).Contains($"/{segment}/", StringComparison.Ordinal);

    private static string GetRepoRoot([CallerFilePath] string? callerFilePath = null)
    {
        // This file lives at <repoRoot>/tests/Architecture.Tests/TelemetryInvariantsTests.cs
        if (string.IsNullOrEmpty(callerFilePath))
            throw new InvalidOperationException("CallerFilePath unavailable");

        var dir = new FileInfo(callerFilePath).Directory; // tests/Architecture.Tests
        return dir?.Parent?.Parent?.FullName
               ?? throw new DirectoryNotFoundException("Could not resolve repo root from caller file path.");
    }

    private static string GetApiRoot() => Path.Combine(GetRepoRoot(), "src", "Api");
}
