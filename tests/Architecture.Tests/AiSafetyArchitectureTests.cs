using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Ai;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Architecture.Tests;

// ============================================================================
// B2 PR-A3 AI safety invariants — four architectural rules:
#pragma warning disable S125 // Explanatory narrative comment; not commented-out code.
//   1. EventId uniqueness in 8000–8999 range (collision guard)
//   2. PII guard: LoggerMessage placeholders in 8000–8999 must be subset of
//      a closed allowlist (catches future contributor adding {Question} /
//      {Answer} / raw token to a safety log)
//   3. Metric-tag literal scan: tag-name arguments at metric construction
//      sites under src/Api/Services/Ai/ must not be raw string literals;
//      they must reference an AiSafetyTelemetry.Tag* / AiToolTelemetry.Tag*
//      constant so the closed-set + cardinality + PII review lives next to
//      the constant declaration. Note: this is a string-literal scan, not
//      a true closed-set proof — see the test's own remarks for what it
//      can and cannot catch.
//   4. Bypass sentinel namespace restriction: AiSafetyErrorCodes.
//      BypassCitationValidationKey may only be referenced from
//      RajFinancial.Api.Services.Ai.* (or test assemblies). Prevents the
//      flag from being set by an endpoint that pipes user-controlled
#pragma warning restore S125
//      ChatOptions through, which would silently bypass AC1 end-to-end.
//
// In addition to the four rules above, this file hosts regression-style
// self-tests for the helper utilities the rules depend on
// (StripCommentsForScan + PlaceholderRegex grammar coverage). Those tests
// are not architectural invariants on the product code — they exist to
// prevent the scanners themselves from regressing.
// ============================================================================
public class AiSafetyArchitectureTests
{
    private static readonly Assembly ApiAssembly =
        typeof(AiRequestContextMiddleware).Assembly;

    private const int AiRangeStart = 8000;
    private const int AiRangeEnd = 8999;
    private const string AttachmentCount = "AttachmentCount";
    private const string FailureKind = "FailureKind";
    private const string ErrorType = "ErrorType";
    private const string ContentType = "ContentType";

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
        FailureKind,
        "ReasonCode",
        "Reason",
        "Category",
        "LengthBucket",
        "TokenCategory",
        "CapabilityMode",
        "CapabilityProfile",
        "EntityScope",
        // Retry / attempt bookkeeping
        "Attempt",
        "Budget",
        "BudgetRemaining",
        "RetryAttempts",
        // Request bookkeeping (counts only, never bodies)
        "ToolCount",
        "QuestionLength",
        "ResponseLength",
        "CitationCount",
        "DurationMs",
        "ElapsedMs",
        "Deleted",
        "PageCount",
        "BatchSize",
        "Outcome",
        // Tool / scope dimensions
        "ToolName",
        "ToolScope",
        "EntityId",
        "RequiredScope",
        // Confirmation-token dimensions (SHA-256 hex of canonical preview
        // payload JSON — deterministic operation fingerprint; no PII content
        // is recoverable from a 256-bit hash, but two identical operations
        // share a hash, which is intentional for confirm-time payload binding).
        "PayloadHash",
        // Provider startup config (non-PII; env var names + URLs only,
        // never secret values)
        "BaseUrl",
        "ApiKeyEnvVar",
        // Name of a telemetry instrument, a constant in this code (event 8290)
        "Instrument",
        // Exception type metadata (FullName only, never .Message)
        "ExceptionType",
        ErrorType,
        // AC8 safety-invariant taxonomy (closed-set values defined in
        // AiSafetyTelemetry.Invariant* constants).
        "SafetyInvariant",
        // Argument key from a closed allow-list (AiConfirmArgumentNames etc.).
        // Never the argument *value* — that could carry PII; only the key
        // name (e.g., "confirmation_token", "payload_hash") is logged.
        "ArgName",
        // Length-only stand-in for an attacker-controlled string (the raw
        // payload_hash from the HTTP boundary). Logging only the length
        // prevents log flooding / unsafe log content. Used by AiConfirmFunction
        // when validating the presented payload_hash format.
        "PayloadHashLength",
        // Server-side payload-hash recomputation diagnostics (AiConfirmFunction
        // re-canonicalizes the model-presented args at confirm time and
        // compares to the model-presented hash; on mismatch we log only the
        // bounded lengths of both inputs, NEVER the values themselves —
        // presented is attacker-controlled, computed fingerprints user args).
        "PresentedHashLength",
        "ComputedHashLength",
        // Partner WritePreview tool names — surfaced on a Confirm-tool binding
        // mismatch so operators can spot cross-tool replay attempts. Never
        // attacker-controlled (both names come from the registered tool set).
        "ExpectedPreviewToolName",
        "ActualPreviewToolName",
        // AB#688 multimodal Ask: counts (no bodies). ErrorCode is the stable
        // response-envelope code emitted by ExceptionMiddleware /
        // AiAskMultimodalFunction (closed set: AiSafetyErrorCodes.AskAttachment*
        // / AskMultimodalMalformedRequest, MiddlewareErrorCodes.*, plus the
        // function-local AI_ASK_CANCELED tag for OperationCanceledException —
        // never attacker-controlled). StatusCode is the integer HTTP code
        // emitted to the caller.
        AttachmentCount,
        "ErrorCode",
        "StatusCode",
    };

    // Strip {{ and }} escape sequences (literal braces in LoggerMessage
    // templates) before applying PlaceholderRegex so escaped braces do not
    // produce false-positive matches like "{NotAPlaceholder}".
    private static readonly Regex BraceEscapeRegex = new(
        @"\{\{|\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PlaceholderRegex = new(
        // M.E.Logging template grammar (round-13/15 hardening): the name may be
        // followed by an OPTIONAL alignment specifier (`,N` / `,-N`) and an
        // OPTIONAL format specifier (`:format`). Standard composite-format
        // syntax permits whitespace around the comma (`{Name, 10}`) and
        // before the colon (`{Name :format}`); without permissive whitespace
        // a contributor could smuggle a forbidden placeholder past the
        // allowlist by writing `{Question, 10}` or `{Answer , -20:trim}`.
        @"\{\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:,\s*-?\d+\s*)?(?::[^}]*)?\}",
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

    // AB#1137, AGENTS.md security logging: these events cannot accept payloads, identities
    // or raw exceptions, even through an otherwise permitted AI placeholder.
    [Theory]
    [InlineData(typeof(AiAskAttachmentGate), 8242, LogLevel.Warning, AttachmentCount)]
    [InlineData(typeof(AiAskAttachmentGate), 8243, LogLevel.Warning)]
    [InlineData(typeof(AiAskAttachmentGate), 8245, LogLevel.Warning)]
    [InlineData(typeof(AiAskMultimodalFunction), 8224, LogLevel.Error, FailureKind, ErrorType)]
    [InlineData(typeof(AiAskMultimodalTelemetry), 8244, LogLevel.Error, FailureKind, ErrorType)]
    [InlineData(typeof(ContentNegotiationMiddleware), 5501, LogLevel.Debug, ContentType, "ResponseFormat")]
    [InlineData(typeof(ValidationMiddleware), 5400, LogLevel.Debug, ContentType)]
    public void Multimodal_diagnostic_events_only_accept_their_approved_fields(
        Type owner, int eventId, LogLevel level, params string[] fields)
    {
        var site = owner.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(m => new { Method = m, Log = m.GetCustomAttribute<LoggerMessageAttribute>() })
            .Should().ContainSingle(x => x.Log != null && x.Log.EventId == eventId,
                "{0} must declare event {1}", owner, eventId).Which;

        site.Log!.Level.Should().Be(level);
        var template = BraceEscapeRegex.Replace(site.Log.Message ?? string.Empty, string.Empty);
        PlaceholderRegex.Matches(template).Select(m => m.Groups["name"].Value).Should().Equal(fields);
        site.Method.GetParameters().Select(p => p.ParameterType).Should()
            .Equal(fields.Select(field => field == AttachmentCount ? typeof(int) : typeof(string)));
    }

    [Fact]
    public void Ai_safety_metric_tag_names_must_not_be_string_literals()
    {
        // String-literal scan for metric tag NAMES (the first argument to
        // `new KeyValuePair<string, object?>(...)` in counter `Add(...)` /
        // histogram `Record(...)` call sites within src/Api/Services/Ai/).
        // Any tag-name passed as a raw string literal bypasses the
        // AiSafetyTelemetry.Tag* allowlist (and the cardinality + remarks
        // discipline that lives next to those constants). This test scans the
        // AI source tree and asserts every tag-name argument is NOT a raw
        // string literal — i.e. it must be some non-literal expression
        // (typically a member-access like `AiSafetyTelemetry.TagProviderKey`,
        // but a local/parameter would also pass). The constant DECLARATIONS
        // in AiSafetyTelemetry.cs and AiToolTelemetry.cs are excluded.
        //
        // What this test does NOT catch: an attacker (or careless
        // contributor) introducing a *different* private constant or local
        // variable that holds an unapproved tag name and passing it through
        // the same `tagList.Add(name, value)` shape. A true closed-set proof
        // ("name must be a member-access of `AiSafetyTelemetry.Tag*` /
        // `AiToolTelemetry.Tag*`") needs Roslyn-based symbolic analysis,
        // which is out of scope for the current scan. Code review of new
        // tag-name constants + the named test scope above is the
        // compensating control.
        var apiSrcRoot = LocateApiSrcRoot();
        var aiRoot = Path.Combine(apiSrcRoot, "Services", "Ai");

#pragma warning disable S125 // Explanatory narrative comment block; not commented-out code.
        // Tag-construction patterns we need to catch (METRIC tags only —
        // activity tags via *.SetTag/*.AddTag are intentionally excluded
        // because activities permit higher-cardinality keys like `ai.model`):
        //   1. new KeyValuePair<string, object?>("name", value)
        //   2. KeyValuePair.Create("name", value) — factory form
        //   3. tagList.Add("name", value) — TagList helper used to build
        //      metric-tag bundles before passing to Counter<>.Add / Histogram<>.Record
        // Codebase always uses single-line literals for tag construction so a
        // multi-line top-level scan is unnecessary.
#pragma warning restore S125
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

    [Fact]
    public void All_Ai_functions_must_carry_AiToolCalling_RateLimitPolicy()
    {
        // Every public Function under RajFinancial.Api.Functions.Ai.* MUST be
        // protected by [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)].
        // Without this attribute the rate-limit middleware resolves the policy
        // to None and the endpoint ships without abuse protection — defeating
        // the per-endpoint quota model that the AI tool-calling host depends
        // on. Plan.md PR-A3.5 acceptance criterion.
        var aiFunctionTypes = ApiAssembly.GetTypes()
            .Where(t => t.IsClass
                        && !t.IsAbstract
                        && t.Namespace is not null
                        && t.Namespace.StartsWith("RajFinancial.Api.Functions.Ai", StringComparison.Ordinal))
            .ToArray();

        aiFunctionTypes.Should().NotBeEmpty(
            "Expected at least one AI function type under RajFinancial.Api.Functions.Ai.* — " +
            "the AI namespace should not be empty.");

        var violations = new List<string>();

        foreach (var type in aiFunctionTypes)
        {
            var functionMethods = type
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes()
                    .Any(a => a.GetType().FullName == "Microsoft.Azure.Functions.Worker.FunctionAttribute"))
                .ToArray();

            foreach (var method in functionMethods)
            {
                // Skip timer-triggered functions: they are invoked by the
                // Functions runtime on a schedule and do not flow through
                // the HTTP rate-limit middleware. Detected by any parameter
                // carrying [TimerTrigger]. Example: ConfirmTokenCleanupFunction.Run.
                var isTimerTrigger = method.GetParameters().Any(p =>
                    p.GetCustomAttributes().Any(a => a.GetType().FullName ==
                        "Microsoft.Azure.Functions.Worker.TimerTriggerAttribute"));
                if (isTimerTrigger)
                {
                    continue;
                }

                // Resolve [RateLimitPolicy(...)] honoring DefaultRateLimitPolicyResolver
                // semantics: method-level wins, otherwise fall back to a
                // class-level attribute (RateLimitPolicyAttribute targets both).
                var policyAttr = method.GetCustomAttributes()
                    .FirstOrDefault(a => a.GetType().FullName ==
                        "RajFinancial.Api.Services.RateLimit.RateLimitPolicyAttribute")
                    ?? type.GetCustomAttributes()
                        .FirstOrDefault(a => a.GetType().FullName ==
                            "RajFinancial.Api.Services.RateLimit.RateLimitPolicyAttribute");

                if (policyAttr is null)
                {
                    violations.Add($"{type.FullName}.{method.Name} (no [RateLimitPolicy])");
                    continue;
                }

                // The RateLimitPolicyAttribute exposes a Kind property of type
                // RateLimitPolicyKind. Pull it via reflection and assert the
                // value equals AiToolCalling — presence alone is not enough,
                // because [RateLimitPolicy(Bypass)] would otherwise satisfy
                // the test and silently disable the abuse protection this
                // namespace depends on.
                var kindProp = policyAttr.GetType().GetProperty("Kind");
                var kindValue = kindProp?.GetValue(policyAttr);
                var kindName = kindValue?.ToString();
                if (!string.Equals(kindName, "AiToolCalling", StringComparison.Ordinal))
                {
                    violations.Add($"{type.FullName}.{method.Name} (RateLimitPolicyKind={kindName ?? "<null>"})");
                }
            }
        }

        violations.Should().BeEmpty(
            "All AI Function methods (under RajFinancial.Api.Functions.Ai.*) must carry " +
            "[RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)] so the rate-limit middleware " +
            "applies the AI tool-calling quota. Missing attribute on: {0}",
            string.Join(", ", violations));
    }

    [Fact]
    public void Only_CitationValidatingChatClient_may_catch_AiSafetyInvariantViolationException()
    {
        // PR-A4: citation retry is the ONLY place in the API where we
        // intentionally swallow an AiSafetyInvariantViolationException —
        // and only to drive the budgeted re-prompt loop against a JsonMode
        // provider (up to AiSafetyOptions.CitationRetryBudget attempts,
        // capped at AiSafetyOptions.CitationRetryBudgetMax). Catching it
        // elsewhere would let safety violations be silently recovered from,
        // defeating the fail-closed contract enforced by ExceptionMiddleware
        // (422). This test scans src/Api/**/*.cs for any
#pragma warning disable S125 // Explanatory narrative comment block; not commented-out code.
        // `catch (AiSafetyInvariantViolationException` clause and allow-lists
        // only the citation-retry decorator.
#pragma warning restore S125
        var apiSrcRoot = LocateApiSrcRoot();
        const string AllowedRelativePath = "Services/Ai/Citation/CitationValidatingChatClient.cs";
#pragma warning disable S125 // Explanatory narrative comment block; not commented-out code.
        // Copilot review (PR #116, thread PRRT_kwDOF9HAas6Ax92W): switched
        // from a single `catch (AiSafetyInvariantViolationException`
        // substring (defeated by formatting changes — extra whitespace,
        // fully-qualified namespace, line breaks) to a regex that tolerates
        // optional whitespace and an optional namespace qualifier.
        // Copilot review (PR #116, round 4, thread PRRT_kwDOF9HAas6AyKnH):
        // StripCommentsForScan removes // and /* */ comments but per its
        // contract preserves string literals (so verbatim/escape semantics
        // can stay simple). The regex below could in principle match
        // inside a string literal, but the literal "catch (...Exception"
        // pattern is an unrealistic false-positive vector in production
        // code; if a real case appears, prefer extending
        // StripCommentsForScan to also blank out string literals over
        // weakening this regex.
#pragma warning restore S125
        var catchRegex = new System.Text.RegularExpressions.Regex(
            @"catch\s*\(\s*(?:global::)?(?:[\w\.]+\.)?AiSafetyInvariantViolationException\b",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(apiSrcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(apiSrcRoot, file).Replace('\\', '/');
            if (string.Equals(rel, AllowedRelativePath, StringComparison.Ordinal))
            {
                continue;
            }

            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            text = StripCommentsForScan(text);
            if (catchRegex.IsMatch(text))
            {
                violations.Add(rel);
            }
        }

        violations.Should().BeEmpty(
            "Only CitationValidatingChatClient may catch AiSafetyInvariantViolationException " +
            "(PR-A4 retry localization invariant). Catching it elsewhere silently defeats the " +
            "fail-closed safety contract. Found unauthorized catches in: {0}",
            string.Join(", ", violations));
    }

    // A cast from any operand, an "as" cast, or a System.Enum call that names the type.
    private static readonly Regex EntityScopeConversionRegex = new(
        @"(?<!\b(?:typeof|nameof|default|sizeof)\s*)\(\s*(?:[\w.:]+[.:])?EntityScopeRequirement\s*\??\s*\)\s*[\w(@~+-]"
        + @"|\bas\s+(?:[\w.:]+[.:])?EntityScopeRequirement\b"
        + @"|\bEnum\s*\.\s*\w+[^;{}]*\bEntityScopeRequirement\b",
        RegexOptions.CultureInvariant);

    [Theory]
    [InlineData("var s = (EntityScopeRequirement)4;", true)]
    [InlineData("var s = (EntityScopeRequirement)value;", true)]
    [InlineData("var s = (Safety.EntityScopeRequirement) (value + 1);", true)]
    [InlineData("var s = (global::RajFinancial.EntityScopeRequirement?)value;", true)]
    [InlineData("var s = boxed as EntityScopeRequirement?;", true)]
    [InlineData("var s = Enum.Parse<EntityScopeRequirement>(name);", true)]
    [InlineData("var s = Enum.Parse(typeof(EntityScopeRequirement), name);", true)]
    [InlineData("Enum.TryParse(name, out EntityScopeRequirement s);", true)]
    [InlineData("var s = Enum.ToObject(typeof(EntityScopeRequirement), 4);", true)]
    [InlineData("var s = System.Enum.GetValues<EntityScopeRequirement>()[4];", true)]
    [InlineData("void Add(string name, EntityScopeRequirement scope) { }", false)]
    [InlineData("var s = nameof(EntityScopeRequirement) + name;", false)]
    [InlineData("var s = descriptor.EntityScope == EntityScopeRequirement.None;", false)]
    public void Entity_scope_conversion_scan_matches_casts_and_enum_calls(string source, bool expected)
    {
        EntityScopeConversionRegex.IsMatch(source).Should().Be(expected);
    }

    [Fact]
    public void Only_the_scope_check_verifies_and_publishes_the_caller()
    {
        // The compiler already limits creation to VerifiedCaller.Verify (private
        // constructor). A tool must not verify a principal of its own choosing.
        var pattern = new Regex(@"\bVerifiedCaller\s*\.\s*Verify\s*\(|\.\s*PublishTo\s*\(", RegexOptions.CultureInvariant);

        ApiSourceFiles().Where(f => pattern.IsMatch(f.Text)).Select(f => f.Rel)
            .Should().BeEquivalentTo("Services/Ai/Safety/EntityClaimMatcher.cs");
    }

    private static readonly Regex CallerOwnedToolCreateRegex = new(
        @"\bCallerOwnedTool\s*\.\s*Create\s*\(", RegexOptions.CultureInvariant);

    private static readonly Regex OwnIdentityReadRegex = new(
        @"\b(?:ClaimsPrincipal|IAiRequestContextAccessor|FindFirst\w*|FindAll|JwtClaimNames)\b", RegexOptions.CultureInvariant);

    private static bool BuildsCallerOwnedToolAndReadsIdentity(string source) =>
        CallerOwnedToolCreateRegex.IsMatch(source) && OwnIdentityReadRegex.IsMatch(source);

    [Fact]
    public void Files_that_build_caller_owned_tools_do_not_read_the_identity_themselves()
    {
        // The owner comes from the VerifiedCaller parameter only. This is a text
        // scan of the file that calls CallerOwnedTool.Create: it does not follow
        // calls into services in other files.
        ApiSourceFiles().Where(f => BuildsCallerOwnedToolAndReadsIdentity(f.Text)).Select(f => f.Rel)
            .Should().BeEmpty("a caller-owned tool takes the owner from its VerifiedCaller parameter only");
    }

    [Theory]
    [InlineData("CallerOwnedTool.Create((VerifiedCaller c) => c.ObjectId, name);", false)]
    [InlineData("CallerOwnedTool.Create((ClaimsPrincipal p) => 1, name);", true)]
    [InlineData("CallerOwnedTool.Create(M, name); services.GetRequiredService<IAiRequestContextAccessor>();", true)]
    [InlineData("CallerOwnedTool.Create(M, name); p.FindFirstValue(x);", true)]
    [InlineData("CallerOwnedTool.Create(M, name); p.FindFirst(x);", true)]
    [InlineData("CallerOwnedTool.Create(M, name); p.FindAll(x);", true)]
    [InlineData("CallerOwnedTool.Create(M, name); var t = JwtClaimNames.Oid;", true)]
    [InlineData("var t = JwtClaimNames.Oid;", false)]
    public void Identity_read_scan_matches_only_files_that_build_caller_owned_tools(string source, bool expected)
    {
        BuildsCallerOwnedToolAndReadsIdentity(source).Should().Be(expected);
    }

    private static IEnumerable<(string Rel, string Text)> ApiSourceFiles()
    {
        var apiSrcRoot = LocateApiSrcRoot();
        return Directory.EnumerateFiles(apiSrcRoot, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path: f, Rel: Path.GetRelativePath(apiSrcRoot, f).Replace('\\', '/')))
            .Where(f => !f.Rel.StartsWith("obj/", StringComparison.Ordinal) && !f.Rel.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Rel, StripCommentsForScan(File.ReadAllText(f.Path))));
    }

    [Fact]
    public void Production_code_names_CallerOwned_only_in_reviewed_files()
    {
        // Production code may name CallerOwned only where it is declared and
        // enforced, and where the asset tools listed in AssetAiToolsArchitectureTests
        // are registered. Any other reference (an AddAiTool call, a
        // descriptor, a helper that builds one) would register a caller-owned
        // tool without its own review. Casts to EntityScopeRequirement and
        // System.Enum calls on it are forbidden everywhere, so the value cannot
        // be reached by number or by name.
        //
        // This is a text scan. It cannot see a value produced through a type
        // alias, a generic helper, reflection or JSON deserialization.
        // ApplicationServicesRegistrationTests.AddApplicationServices_registers_only_the_reviewed_CallerOwned_AI_tools
        // checks the descriptors that are really registered, which covers those.
        var apiSrcRoot = LocateApiSrcRoot();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "Services/Ai/Safety/EntityScopeRequirement.cs",
            "Services/Ai/Safety/SafetyAIFunction.cs",
            "Services/Ai/Safety/AiConfirmFunction.cs",
            "Services/Ai/Tools/AiToolRegistry.cs",
            "Services/Ai/Tools/Assets/AssetAiToolsRegistration.cs",
        };
        var callerOwnedRegex = new Regex(@"\bCallerOwned\b", RegexOptions.CultureInvariant);
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(apiSrcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(apiSrcRoot, file).Replace('\\', '/');
            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal))
            {
                continue;
            }

            var text = StripCommentsForScan(File.ReadAllText(file));
            if (!allowed.Contains(rel) && callerOwnedRegex.IsMatch(text))
            {
                violations.Add($"{rel} (references CallerOwned)");
            }
            if (EntityScopeConversionRegex.IsMatch(text))
            {
                violations.Add($"{rel} (conversion to EntityScopeRequirement)");
            }
        }

        violations.Should().BeEmpty(
            "the value may only be named where it is declared and enforced, and where the reviewed " +
            "tools are registered. Violations: {0}",
            string.Join(", ", violations));
    }

    [Fact]
    public void CallerOwned_allowlisted_files_do_not_register_AI_tools()
    {
        // The allow-list above lets the enforcement files name CallerOwned; it
        // must not become a back door for a registration in those same files.
        var apiSrcRoot = LocateApiSrcRoot();
        string[] enforcementFiles =
        [
            "Services/Ai/Safety/EntityScopeRequirement.cs",
            "Services/Ai/Safety/SafetyAIFunction.cs",
            "Services/Ai/Safety/AiConfirmFunction.cs",
            "Services/Ai/Tools/AiToolRegistry.cs",
        ];
        var registrationRegex = new Regex(@"\bAddAiTool\s*\(|new\s+AiToolDescriptor\s*\(", RegexOptions.CultureInvariant);

        var offenders = enforcementFiles
            .Where(rel =>
            {
                var path = Path.Join(apiSrcRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                File.Exists(path).Should().BeTrue("allow-listed file {0} must exist", rel);
                return registrationRegex.IsMatch(StripCommentsForScan(File.ReadAllText(path)));
            })
            .ToList();

        offenders.Should().BeEmpty(
            "files allowed to name CallerOwned must not register AI tools. Offenders: {0}",
            string.Join(", ", offenders));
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

    /// <summary>
    /// Strip block (<c>/* ... */</c>) and line (<c>// ...</c>) comments from
    /// C# source for the metric-tag literal and bypass-key scans, while
    /// leaving content inside string and char literals untouched. Round-9:
    /// previously used a single regex that did not understand string
    /// boundaries, so a literal like <c>"https://example.com"</c> would have
    /// its <c>//...</c> tail stripped — corrupting the very tag/bypass-key
    /// scans this method feeds. This is a hand-rolled scanner that
    /// recognises:
    /// <list type="bullet">
    /// <item><description>Regular strings <c>"..."</c> with <c>\\</c>/<c>\"</c> escapes.</description></item>
    /// <item><description>Verbatim strings <c>@"..."</c> with <c>""</c> as the only escape.</description></item>
    /// <item><description>Interpolated regular strings <c>$"..."</c> (escapes as regular).</description></item>
    /// <item><description>Interpolated verbatim strings <c>$@"..."</c> / <c>@$"..."</c>.</description></item>
    /// <item><description>Char literals <c>'x'</c> with <c>\\</c> escape.</description></item>
    /// <item><description>Line comments <c>// ... \n</c> and block comments <c>/* ... */</c>.</description></item>
    /// </list>
    /// Comment regions are blanked (preserving newlines so violation line
    /// numbers stay aligned); everything else is copied through verbatim.
    /// Raw string literals (<c>"""..."""</c>) are intentionally NOT supported
    /// — the API project does not use them today, and adding the lookahead
    /// for the opening fence length would dwarf this method.
    /// </summary>
    private static string StripCommentsForScan(string source)
    {
        var sb = new System.Text.StringBuilder(source.Length);
        var i = 0;
        var n = source.Length;
        while (i < n)
        {
            var c = source[i];

            // Block comment: blank everything until "*/", preserving \r/\n.
            if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                sb.Append(' ').Append(' ');
                i += 2;
                while (i < n && !(source[i] == '*' && i + 1 < n && source[i + 1] == '/'))
                {
                    sb.Append(source[i] is '\n' or '\r' ? source[i] : ' ');
                    i++;
                }
                if (i < n)
                {
                    sb.Append(' ').Append(' ');
                    i += 2;
                }
                continue;
            }

            // Line comment: blank until end of line.
            if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                while (i < n && source[i] != '\n' && source[i] != '\r')
                {
                    sb.Append(' ');
                    i++;
                }
                continue;
            }

            // Verbatim / interpolated-verbatim string: @"..." or $@"..." / @$"...".
            // Escapes inside: "" produces a single ". Newlines allowed.
#pragma warning disable S3358 // Cascading ternary over (char, next-char) cases is the most readable form of this tokenizer dispatch; splitting hurts locality.
            var verbatimStart =
                (c == '@' && i + 1 < n && source[i + 1] == '"') ? 2 :
                (c == '@' && i + 2 < n && source[i + 1] == '$' && source[i + 2] == '"') ? 3 :
                (c == '$' && i + 2 < n && source[i + 1] == '@' && source[i + 2] == '"') ? 3 :
                0;
#pragma warning restore S3358
            if (verbatimStart > 0)
            {
                sb.Append(source, i, verbatimStart);
                i += verbatimStart;
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < n && source[i + 1] == '"')
                        {
                            sb.Append('"').Append('"');
                            i += 2;
                            continue;
                        }
                        sb.Append('"');
                        i++;
                        break;
                    }
                    sb.Append(source[i]);
                    i++;
                }
                continue;
            }

            // Regular string or interpolated regular string: "..." or $"...".
#pragma warning disable S3358 // Cascading ternary over (char, next-char) cases is the most readable form of this tokenizer dispatch.
            var regularStart =
                c == '"' ? 1 :
                (c == '$' && i + 1 < n && source[i + 1] == '"') ? 2 :
                0;
#pragma warning restore S3358
            if (regularStart > 0)
            {
                sb.Append(source, i, regularStart);
                i += regularStart;
                while (i < n)
                {
                    var sc = source[i];
                    if (sc == '\\' && i + 1 < n)
                    {
                        sb.Append(sc).Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (sc == '"')
                    {
                        sb.Append('"');
                        i++;
                        break;
                    }
                    if (sc == '\n' || sc == '\r')
                    {
                        // Unterminated regular string — bail out so we don't
                        // swallow real code. Emit the newline and resume
                        // top-level scanning.
                        break;
                    }
                    sb.Append(sc);
                    i++;
                }
                continue;
            }

            // Char literal: '...'. Escapes with \.
            if (c == '\'')
            {
                sb.Append('\'');
                i++;
                while (i < n)
                {
                    var sc = source[i];
                    if (sc == '\\' && i + 1 < n)
                    {
                        sb.Append(sc).Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (sc == '\'')
                    {
                        sb.Append('\'');
                        i++;
                        break;
                    }
                    if (sc == '\n' || sc == '\r')
                    {
                        break;
                    }
                    sb.Append(sc);
                    i++;
                }
                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    // ========================================================================
    // Round-9: regression tests for StripCommentsForScan. The earlier
    // regex-based implementation treated `//` inside a string literal as a
    // comment-start, which would corrupt the metric-tag and bypass-key scans
    // (PII/security guardrails) any time a tagged literal lived on the same
    // line as a string containing a URL or a `//` sequence.
    // ========================================================================

    [Fact]
    public void StripCommentsForScan_PreservesUrlInRegularStringLiteral()
    {
        const string source = "var x = \"https://example.com/path\"; // trailing";
        var stripped = StripCommentsForScan(source);

        stripped.Should().Contain("\"https://example.com/path\"",
            "// inside a string literal must NOT be treated as a comment start");
        stripped.Should().NotContain("trailing",
            "the line comment AFTER the closing string quote still gets stripped");
    }

    [Fact]
    public void StripCommentsForScan_PreservesUrlInVerbatimStringLiteral()
    {
        const string source = "var x = @\"https://example.com/a\"\"b\"; // tail";
        var stripped = StripCommentsForScan(source);

        stripped.Should().Contain("@\"https://example.com/a\"\"b\"",
            "verbatim string with \"\" escape must pass through unchanged");
        stripped.Should().NotContain("tail");
    }

    [Fact]
    public void StripCommentsForScan_PreservesUrlInInterpolatedString()
    {
        const string source = "var x = $\"https://{host}/path\"; // c";
        var stripped = StripCommentsForScan(source);

        stripped.Should().Contain("$\"https://{host}/path\"");
        stripped.Should().NotContain("// c");
    }

    [Theory]
    [InlineData("var x = $@\"https://{h}/p\"; // c")]
    [InlineData("var x = @$\"https://{h}/p\"; // c")]
    public void StripCommentsForScan_PreservesUrlInInterpolatedVerbatimString(string source)
    {
        var stripped = StripCommentsForScan(source);

        stripped.Should().Contain("https://{h}/p",
            "$@/@$ verbatim-interpolated strings must keep // intact");
        stripped.Should().NotContain("// c");
    }

    [Fact]
    public void StripCommentsForScan_HandlesEscapedQuoteInRegularString()
    {
        const string source = "var x = \"a\\\"//b\"; var y = 1;";
        var stripped = StripCommentsForScan(source);

        // The // is inside the string (the \" is an escaped quote, not a
        // closer) so it must NOT terminate the line. var y = 1; survives.
        stripped.Should().Contain("var y = 1;");
    }

    [Fact]
    public void StripCommentsForScan_HandlesCharLiteralWithSlash()
    {
        const string source = "var c = '/'; var y = 1;";
        var stripped = StripCommentsForScan(source);

        // A bare '/' char literal must NOT be misread as a comment start.
        stripped.Should().Contain("var y = 1;");
    }

    [Fact]
    public void StripCommentsForScan_StripsLineCommentOutsideStrings()
    {
        const string source = "var x = 1; // gone\nvar y = 2;";
        var stripped = StripCommentsForScan(source);

        stripped.Should().NotContain("gone");
        stripped.Should().Contain("var x = 1;");
        stripped.Should().Contain("var y = 2;");
    }

    [Fact]
    public void StripCommentsForScan_StripsBlockCommentOutsideStrings()
    {
        const string source = "var x = /* hidden */ 1;";
        var stripped = StripCommentsForScan(source);

        stripped.Should().NotContain("hidden");
        stripped.Should().Contain("var x =");
        stripped.Should().Contain("1;");
    }

    [Fact]
    public void StripCommentsForScan_PreservesNewlineCountForLineAlignment()
    {
        const string source = "a // x\nb\n/* y\nz */\nc";
        var stripped = StripCommentsForScan(source);

        stripped.Count(ch => ch == '\n').Should().Be(4,
            "violation messages reference source line numbers — newlines must survive");
    }

    // Round-12: explicit self-test for PlaceholderRegex's grammar coverage so a
    // future simplification of the pattern can't silently drop alignment
    // support and re-open the `{Question,10}` bypass that round-13 closed.
    [Theory]
    [InlineData("{Foo}", "Foo")]
    [InlineData("{Foo:G}", "Foo")]
    [InlineData("{Foo,10}", "Foo")]
    [InlineData("{Foo,-10}", "Foo")]
    [InlineData("{Foo,10:G}", "Foo")]
    [InlineData("{Foo,-10:N2}", "Foo")]
    [InlineData("{Foo, 10}", "Foo")]
    [InlineData("{Foo , -10}", "Foo")]
    [InlineData("{Foo, -10:N2}", "Foo")]
    [InlineData("{ Foo }", "Foo")]
    public void PlaceholderRegex_RecognizesAlignmentAndFormat(string template, string expected)
    {
        var match = PlaceholderRegex.Match(template);
        match.Success.Should().BeTrue($"M.E.Logging accepts `{template}` and the allowlist scan must too");
        match.Groups["name"].Value.Should().Be(expected);
    }
}
