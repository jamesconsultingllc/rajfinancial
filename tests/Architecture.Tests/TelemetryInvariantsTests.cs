using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Enforces the telemetry-layering contract documented in
/// <c>AGENTS.md → Observability</c> and <c>docs/patterns/service-function-pattern.md §3.1</c>:
///
/// <list type="bullet">
///   <item>Cross-cutting tags (<c>user.id</c>, <c>user.tenant_id</c>, <c>user.role</c>,
///         <c>http.method</c>, <c>http.route</c>, <c>route.template</c>) are owned by
///         <c>CrossCuttingActivityEnricher</c> (an <c>ActivityListener</c>) which reads
///         <c>AmbientRequestContext</c> populated by middleware. No other file under
///         <c>src/Api/</c> may declare a constant with one of these literal values, nor
///         pass these literals to <c>SetTag</c>.</item>
///   <item>The only allow-listed sites are the enricher (which declares the tag names)
///         and middleware that retro-tags activities via the enricher's helper.</item>
/// </list>
/// </summary>
public class TelemetryInvariantsTests
{
    private static readonly string[] ForbiddenTagValues =
    [
        "user.id",
        "user.tenant_id",
        "user.role",
        "http.method",
        "http.route",
        "route.template",
    ];

    // Files under src/Api/ that are legitimately allowed to mention the
    // forbidden tag values.
    private static readonly string[] AllowedFileSuffixes =
    [
        "Observability/CrossCuttingActivityEnricher.cs",
    ];

    [Fact]
    public void FunctionsAndServices_ShouldNotSetCrossCuttingTelemetryTags()
    {
        var apiRoot = GetApiRoot();
        var violations = new List<string>();

        var filesToScan = EnumerateApiCsFiles(apiRoot)
            .Where(f => ContainsSegment(f, "Functions") || ContainsSegment(f, "Services") || ContainsSegment(f, "Middleware"))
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
        }

        violations.Should().BeEmpty(
            "Functions, services, and middleware must not set cross-cutting telemetry tags " +
            "directly — they are applied automatically by CrossCuttingActivityEnricher. Violations:\n" +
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
            "Cross-cutting tag values (user.id, user.tenant_id, user.role, http.method, " +
            "http.route, route.template) must only be declared in CrossCuttingActivityEnricher. " +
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
