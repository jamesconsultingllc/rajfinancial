// Copyright (c) RAJ Financial. All rights reserved.

// Reports JetBrains InspectCode results for the code-inspection workflow.
// Run as a .NET file-based app so the job needs nothing beyond the .NET SDK:
//
//   dotnet run .github/scripts/report-inspectcode.cs -- <sarif> <changed-files.txt> [ignored-rules]
//
// Fails (exit 1) when the SARIF has a warning-level result, not in the
// comma-separated ignored rules, located in one of the changed files.
// Each such result is printed as a GitHub Actions ::error annotation.
using System.Text.Json;
using RajFinancial.Ci;

if (args.Length < 2)
{
    await Console.Error.WriteLineAsync("usage: report-inspectcode.cs <sarif> <changed-files.txt> [ignored-rules]");
    return 2;
}

var ignored = (args.Length > 2 ? args[2] : string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .ToHashSet(StringComparer.Ordinal);

var changed = (await File.ReadAllLinesAsync(args[1]))
    .Where(line => !string.IsNullOrWhiteSpace(line))
    .Select(line => Normalize(line.Trim()))
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

using var sarif = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
var failures = sarif.RootElement.GetProperty("runs")[0].GetProperty("results")
    .EnumerateArray()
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

// The result as a blocking issue, or null when it is not a warning, its rule is
// ignored, or it is outside the changed files.
static Issue? ToBlockingIssue(JsonElement result, HashSet<string> ignored, HashSet<string> changed)
{
    var level = result.TryGetProperty("level", out var l) ? l.GetString() : null;
    var rule = result.TryGetProperty("ruleId", out var r) ? r.GetString() ?? string.Empty : string.Empty;
    if (level != "warning" || ignored.Contains(rule))
    {
        return null;
    }

    var location = result.GetProperty("locations")[0].GetProperty("physicalLocation");
    var file = Normalize(location.GetProperty("artifactLocation").GetProperty("uri").GetString() ?? string.Empty);
    if (!changed.Contains(file))
    {
        return null;
    }

    var line = location.TryGetProperty("region", out var region) && region.TryGetProperty("startLine", out var start)
        ? start.GetInt32()
        : 1;
    var message = result.GetProperty("message").GetProperty("text").GetString() ?? string.Empty;
    return new Issue(file, line, rule, message);
}

namespace RajFinancial.Ci
{
    /// <summary>A blocking InspectCode result in a changed file.</summary>
    internal sealed record Issue(string File, int Line, string Rule, string Message);
}
