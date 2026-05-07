using System;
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
    private static readonly string[] AllowedPlaceholders =
    [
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
    ];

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
                return PlaceholderRegex.Matches(template)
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
}
