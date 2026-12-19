// Copyright (c) RAJ Financial. All rights reserved.

// Reports JetBrains InspectCode results for the code-inspection workflow.
// Run as a .NET file-based app so the job needs nothing beyond the .NET SDK:
//
//   dotnet run .github/scripts/report-inspectcode.cs -- <sarif> <changed-files.txt> [ignored-rules]
//
// Fails (exit 1) when the SARIF has a warning-level result, not in the
// comma-separated ignored rules, located in one of the changed files.
// Each such result is printed as a GitHub Actions ::error annotation.
//
// Matching follows the PowerShell step this replaced: the level, rule and file
// comparisons ignore case, and neither the rule list nor the file list is
// trimmed. A SARIF without runs or results, and results without a physical
// file location, count as nothing to report.
// Tests: .github/scripts/report-inspectcode.tests.sh
using System.Text.Json;
using RajFinancial.Ci;

if (args.Length < 2)
{
    await Console.Error.WriteLineAsync("usage: report-inspectcode.cs <sarif> <changed-files.txt> [ignored-rules]");
    return 2;
}

var ignored = (args.Length > 2 ? args[2] : string.Empty)
    .Split(',')
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

var changed = (await File.ReadAllLinesAsync(args[1]))
    .Select(Normalize)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

using var sarif = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
var failures = Results(sarif.RootElement)
    .Select(result => ToBlockingIssue(result, ignored, changed))
    .OfType<Issue>()
    .ToList();

if (failures.Count == 0)
{
    Console.WriteLine("::notice::No blocking inspection issues in changed files.");
    return 0;
}

Console.WriteLine($"::error::{failures.Count} blocking inspection issue(s) in changed files:");
foreach (var issue in failures)
{
    Console.WriteLine($"::error file={issue.File},line={issue.Line},title={issue.Rule}::{issue.Message}");
}

return 1;

static string Normalize(string path) => path.Replace('\\', '/');

// results of the first run; none when the SARIF has no runs or no results.
static IEnumerable<JsonElement> Results(JsonElement root)
{
    if (!root.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array || runs.GetArrayLength() == 0)
    {
        return [];
    }

    return runs[0].TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array
        ? results.EnumerateArray()
        : [];
}

// The first location's physical file, or null when the result has none.
static string? FileOf(JsonElement result)
{
    if (!result.TryGetProperty("locations", out var locations) ||
        locations.ValueKind != JsonValueKind.Array ||
        locations.GetArrayLength() == 0 ||
        !locations[0].TryGetProperty("physicalLocation", out var physical) ||
        !physical.TryGetProperty("artifactLocation", out var artifact) ||
        !artifact.TryGetProperty("uri", out var uri))
    {
        return null;
    }

    return uri.GetString() is { Length: > 0 } path ? Normalize(path) : null;
}

static int LineOf(JsonElement result)
{
    var physical = result.GetProperty("locations")[0].GetProperty("physicalLocation");
    return physical.TryGetProperty("region", out var region) && region.TryGetProperty("startLine", out var start)
        ? start.GetInt32()
        : 1;
}

// The result as a blocking issue, or null when it is not a warning, its rule is
// ignored, or it is not in a changed file.
static Issue? ToBlockingIssue(JsonElement result, HashSet<string> ignored, HashSet<string> changed)
{
    var level = result.TryGetProperty("level", out var l) ? l.GetString() : null;
    // A missing ruleId is never ignored (PowerShell compared $null, which matches no entry).
    var rule = result.TryGetProperty("ruleId", out var r) ? r.GetString() : null;
    if (!string.Equals(level, "warning", StringComparison.OrdinalIgnoreCase) || (rule is not null && ignored.Contains(rule)))
    {
        return null;
    }

    var file = FileOf(result);
    if (file is null || !changed.Contains(file))
    {
        return null;
    }

    var message = result.TryGetProperty("message", out var m) && m.TryGetProperty("text", out var t)
        ? t.GetString() ?? string.Empty
        : string.Empty;
    return new Issue(file, LineOf(result), rule ?? string.Empty, message);
}

namespace RajFinancial.Ci
{
    /// <summary>A blocking InspectCode result in a changed file.</summary>
    internal sealed record Issue(string File, int Line, string Rule, string Message);
}
