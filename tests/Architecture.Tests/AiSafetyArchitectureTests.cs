using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware.Ai;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// B2 PR-A3 AI safety invariants — three architectural rules:
//   1. EventId uniqueness in 8000–8999 range (collision guard)
//   2. PII guard: LoggerMessage placeholders in 8000–8999 must be subset of
//      a closed allowlist (catches future contributor adding {Question} /
//      {Answer} / raw token to a safety log)
//   3. Bypass sentinel namespace restriction: AiSafetyErrorCodes.
//      BypassCitationValidationKey may only be referenced from
//      RajFinancial.Api.Services.Ai.* (or test assemblies). Prevents the
//      flag from being set by an endpoint that pipes user-controlled
//      ChatOptions through, which would silently bypass AC1 end-to-end.
// ============================================================================
public class AiSafetyArchitectureTests
{
    private static readonly Assembly ApiAssembly =
        typeof(AiRequestContextMiddleware).Assembly;

    private const int AiRangeStart = 8000;
    private const int AiRangeEnd = 8999;

    // Closed-set allowlist of placeholder names permitted in [LoggerMessage]
    // templates within the AI domain (8000–8999). Any new field must be added
    // here AND reviewed for PII. Specifically forbidden by absence: Question,
    // Answer, Json, Response, Body, Token, RawText, Content, Message.
    private static readonly HashSet<string> AllowedPlaceholders = new(StringComparer.Ordinal)
    {
        // Identity (hashed only)
        "CallerSubjectHash",
        // Provider/model dimensions
        "ProviderId",
        "Model",
        "Mode",
        // Validation outcome (closed enums / categories)
        "FailureKind",
        "ReasonCode",
        "Reason",
        "Category",
        "LengthBucket",
        "TokenCategory",
        "CapabilityMode",
        "EntityScope",
        // Retry / attempt bookkeeping
        "Attempt",
        "BudgetRemaining",
        // Request bookkeeping (counts only, never bodies)
        "ToolCount",
        "QuestionLength",
        "ResponseLength",
        "CitationCount",
        "DurationMs",
        "Outcome",
        // Tool / scope dimensions
        "ToolName",
        "ToolScope",
        "EntityId",
        "RequiredScope",
        // Provider startup config (non-PII; env var names + URLs only,
        // never secret values)
        "BaseUrl",
        "ApiKeyEnvVar",
        // Exception type metadata (FullName only, never .Message)
        "ExceptionType",
        "ErrorType",
    };

    // Strip {{ and }} escape sequences (literal braces in LoggerMessage
    // templates) before applying PlaceholderRegex so escaped braces do not
    // produce false-positive matches like "{NotAPlaceholder}".
    private static readonly Regex BraceEscapeRegex = new(
        @"\{\{|\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PlaceholderRegex = new(
        @"\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?::[^}]*)?\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Ai_domain_LoggerMessage_EventIds_must_be_unique()
    {
        var aiEventIds = ApiAssembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => new
            {
                Method = m,
                Attr = m.GetCustomAttribute<LoggerMessageAttribute>(),
            })
            .Where(x => x.Attr is not null)
            .Where(x => x.Attr!.EventId >= AiRangeStart && x.Attr.EventId <= AiRangeEnd)
            .Select(x => new
            {
                EventId = x.Attr!.EventId,
                Location = $"{x.Method.DeclaringType?.FullName}.{x.Method.Name}",
            })
            .ToList();

        var duplicates = aiEventIds
            .GroupBy(x => x.EventId)
            .Where(g => g.Count() > 1)
            .Select(g => new
            {
                EventId = g.Key,
                Sites = string.Join(", ", g.Select(x => x.Location)),
            })
            .ToList();

        duplicates.Should().BeEmpty(
            "EventIds in the AI domain (8000–8999) must be unique to prevent collisions like " +
            "PR-A3 round-1 finding (8103 used by both CitationValidatingChatClient and " +
            "SafetyAIFunction.EntityScopeViolation). Duplicates: {0}",
            string.Join(" | ", duplicates.Select(d => $"{d.EventId} -> {d.Sites}")));
    }

    [Fact]
    public void Ai_domain_LoggerMessage_placeholders_must_be_in_allowlist()
    {
        var violations = ApiAssembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => new
            {
                Method = m,
                Attr = m.GetCustomAttribute<LoggerMessageAttribute>(),
            })
            .Where(x => x.Attr is not null)
            .Where(x => x.Attr!.EventId >= AiRangeStart && x.Attr.EventId <= AiRangeEnd)
            .SelectMany(x =>
            {
                var template = x.Attr!.Message ?? string.Empty;
                // Remove {{ and }} escape sequences so they do not produce
                // false placeholder matches.
                var stripped = BraceEscapeRegex.Replace(template, string.Empty);
                return PlaceholderRegex.Matches(stripped)
                    .Select(m => m.Groups["name"].Value)
                    .Where(name => !AllowedPlaceholders.Contains(name))
                    .Select(name => new
                    {
                        EventId = x.Attr.EventId,
                        Placeholder = name,
                        Location = $"{x.Method.DeclaringType?.FullName}.{x.Method.Name}",
                        Template = template,
                    });
            })
            .ToList();

        violations.Should().BeEmpty(
            "LoggerMessage templates in the AI domain (8000–8999) must use placeholders from the " +
            "closed PII-safe allowlist. Any new field requires an explicit allowlist addition + " +
            "PII review (plan.md PR-A3 v3 lines 1458-1467). Violations: {0}",
            string.Join(" | ", violations.Select(v => $"EventId {v.EventId} at {v.Location}: {{{v.Placeholder}}} in \"{v.Template}\"")));
    }

    [Fact]
    public void Ai_safety_metric_tags_must_use_AiSafetyTelemetry_constants()
    {
        // Closed-set enforcement for metric tag NAMES (the first argument to
        // `new KeyValuePair<string, object?>(...)` in counter `Add(...)` /
        // histogram `Record(...)` call sites within src/Api/Services/Ai/).
        // Any tag-name passed as a raw string literal bypasses the
        // AiSafetyTelemetry.Tag* allowlist (and the cardinality + remarks
        // discipline that lives next to those constants). This test scans the
        // AI source tree and asserts every tag-name argument is a
        // member-access expression (e.g. `AiSafetyTelemetry.TagProviderKey`)
        // rather than a string literal. The constant DECLARATIONS in
        // AiSafetyTelemetry.cs and AiToolTelemetry.cs are excluded.
        var apiSrcRoot = LocateApiSrcRoot();
        var aiRoot = Path.Combine(apiSrcRoot, "Services", "Ai");

        // Tag-construction patterns we need to catch (METRIC tags only —
        // activity tags via *.SetTag/*.AddTag are intentionally excluded
        // because activities permit higher-cardinality keys like `ai.model`):
        //   1. new KeyValuePair<string, object?>("name", value)
        //   2. KeyValuePair.Create("name", value) — factory form
        //   3. tagList.Add("name", value) — TagList helper used to build
        //      metric-tag bundles before passing to Counter<>.Add / Histogram<>.Record
        // Codebase always uses single-line literals for tag construction so a
        // multi-line top-level scan is unnecessary.
        //
        // Round-5 review: a previous "target-typed new" branch
        // (`new\("name", ... object\?`) was dropped — in real call sites
        // `object?` only appears in the variable's type declaration, never
        // on the same line as the constructor invocation, so the pattern
        // never matched. Real target-typed-new sites are caught indirectly
        // by branch 3 (the `tagList.Add(...)` form is the dominant pattern
        // in this codebase) plus branches 1 and 2. Roslyn-based scanning
        // would be more precise but adds dependencies; the current set
        // covers every metric-tag construction site present today.
        var literalTagRegex = new Regex(
            "(?:" +
            // 1. explicit KeyValuePair<string, object?>(literal,
            //    Round-8: literal class is `[^"\r\n]+` (not `[^"]+`) so the
            //    pattern can't accidentally span newlines into another line's
            //    code — every metric-tag construction in this codebase is
            //    single-line, and the constraint reduces backtracking work.
            "new\\s+KeyValuePair<string,\\s*object\\?>\\(\\s*\"[^\"\r\n]+\"\\s*," +
            // 2. KeyValuePair.Create(literal,
            "|KeyValuePair\\.Create\\(\\s*\"[^\"\r\n]+\"\\s*," +
            // 3. <tag-named-receiver>.Add("name",  — TagList.Add and similar
            //    metric-tag builders. Round-7: tightened from the broad
            //    `[A-Za-z0-9_]*tag[A-Za-z0-9_]*` substring match (which fired
            //    on identifiers like `stage`/`heritage`/`hashtag` and could
            //    even hit comments/doc strings) to an explicit allowlist of
            //    receivers actually used for metric-tag construction in this
            //    codebase: `tagList`, `tags`, `metricTags`, `TagList`, plus a
            //    handful of common variants. Add new tag-receiver names here
            //    when introducing a new metric-tag construction site.
            "|\\b(?:tagList|tags|metricTags|TagList|TagListBuilder|telemetryTags|aiTags)\\.Add\\(\\s*\"[^\"\r\n]+\"\\s*," +
            ")",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(aiRoot, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(apiSrcRoot, file).Replace('\\', '/');
            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal))
            {
                continue;
            }
            // Exempt the constant-declaration sites themselves.
            if (rel.EndsWith("Safety/AiSafetyTelemetry.cs", StringComparison.Ordinal) ||
                rel.EndsWith("Telemetry/AiToolTelemetry.cs", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            text = StripCommentsForScan(text);
            foreach (Match m in literalTagRegex.Matches(text))
            {
                violations.Add($"{rel}: {m.Value.Trim()}");
            }
        }

        violations.Should().BeEmpty(
            "Metric tag names emitted from src/Api/Services/Ai/ must reference an AiSafetyTelemetry.Tag* " +
            "(or AiToolTelemetry.Tag*) constant — never a raw string literal. The constant declaration " +
            "is the single source of truth for cardinality + PII review (plan.md PR-A3 v3 closed-set " +
            "metric-tag policy). Violations: {0}",
            string.Join(" | ", violations));
    }

    [Fact]
    public void BypassCitationValidationKey_is_only_referenced_from_Services_Ai_namespace()
    {
        // The bypass sentinel disables AC1 citation validation. Setting it from
        // any endpoint that accepts user-controlled ChatOptions is an
        // exfiltration path. This test scans the API source tree and asserts
        // that only files under src/Api/Services/Ai/ reference the bypass key
        // (by symbolic name OR by the literal sentinel string). The declaration
        // in src/Shared (AiSafetyErrorCodes.cs) is excluded since it owns the
        // constant.
        var apiSrcRoot = LocateApiSrcRoot();
        var bypassKeyValue = AiSafetyErrorCodes.BypassCitationValidationKey;
        const string SymbolicName = "BypassCitationValidationKey";
        const string AllowedRelativePrefix = "Services/Ai/";

        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(apiSrcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(apiSrcRoot, file).Replace('\\', '/');
            if (rel.StartsWith(AllowedRelativePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            // Skip generated obj/bin output
            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            // Round-8: strip comments before the bypass-key scan so that
            // documenting the sentinel name in a remarks/doc-comment outside
            // Services/Ai/ does not fail the architecture test. Actual code
            // references and string-literal references still get caught.
            text = StripCommentsForScan(text);
            if (text.Contains(SymbolicName, StringComparison.Ordinal) ||
                text.Contains($"\"{bypassKeyValue}\"", StringComparison.Ordinal))
            {
                violations.Add(rel);
            }
        }

        violations.Should().BeEmpty(
            "AiSafetyErrorCodes.BypassCitationValidationKey may only be referenced from " +
            "src/Api/Services/Ai/* — referencing it elsewhere would let unauthorized callers " +
            "bypass AC1 citation validation. Found references in: {0}",
            string.Join(", ", violations));
    }

    private static string LocateApiSrcRoot()
    {
        // Walk up from the test assembly location to find the repo root, then
        // resolve src/Api. The test assembly lives at
        // tests/Architecture.Tests/bin/Debug/net10.0/.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "RajFinancial.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException(
                "Could not locate repository root from test assembly location " +
                $"'{AppContext.BaseDirectory}'.");
        }

        return Path.Combine(dir.FullName, "src", "Api");
    }

    private static readonly Regex CommentStrippingRegex = new(
        @"/\*[\s\S]*?\*/|//[^\r\n]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Strip block (<c>/* ... */</c>) and line (<c>// ...</c>) comments from
    /// C# source for the purposes of the metric-tag literal scan. Preserves
    /// line count by NOT collapsing whitespace, so violation messages still
    /// roughly correspond to source lines. Strings are left untouched (a
    /// hardcoded tag literal in code is exactly what the scan wants to catch);
    /// the trade-off is that a comment containing <c>// ...</c> sequences
    /// inside a string literal could over-strip, but that's acceptable for an
    /// architecture-test heuristic.
    /// </summary>
    private static string StripCommentsForScan(string source) =>
        CommentStrippingRegex.Replace(source, match =>
            new string(match.Value.Select(c => c == '\n' || c == '\r' ? c : ' ').ToArray()));
}
