using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Enforces the client-facing error-message contract (AB#1234, OWASP A10:2025):
/// nothing derived from a caught exception's <c>Message</c> may reach a client.
///
/// <list type="bullet">
///   <item>The message of a domain exception (<c>NotFoundException</c>, <c>ValidationException</c>,
///         <c>ConflictException</c>, <c>BusinessRuleException</c>, <c>RateLimitedException</c>) is
///         client-facing text written by our own code. 401, 403 and 5xx responses use fixed
///         messages from <c>ClientErrorMessages</c> whatever the exception says.</item>
///   <item>A caught exception's <c>Message</c> (framework, driver or inner exception) can carry type
///         names, connection details or stack data. No file under <c>src/Api/</c> may read it: pass the
///         exception itself to a <c>[LoggerMessage]</c> method instead, and give the client a fixed
///         message.</item>
///   <item>The only allow-listed file is <c>ExceptionMiddleware</c>, which logs the messages of the
///         exceptions it translates; its response bodies are pinned by
///         <c>ExceptionMiddlewareResponseTests</c>.</item>
/// </list>
/// </summary>
public class ExceptionMessageInvariantsTests
{
    private static readonly string[] AllowedFileSuffixes =
    [
        "Middleware/Exception/ExceptionMiddleware.cs",
    ];

    // Captures the variable name of a catch clause, with or without an exception filter.
    private static readonly Regex CatchVariablePattern = new(
        @"catch\s*\(\s*[\w.]+\s+(?<name>\w+)\s*\)",
        RegexOptions.Compiled);

    [Fact]
    public void CaughtExceptionMessages_ShouldNotBeReadOutsideExceptionMiddleware()
    {
        var violations = new List<string>();

        foreach (var file in EnumerateApiCsFiles(GetApiRoot()))
        {
            if (AllowedFileSuffixes.Any(suffix => Normalize(file).EndsWith(suffix, StringComparison.Ordinal)))
                continue;

            var lines = File.ReadAllLines(file);
            var catchVariables = lines
                .SelectMany(line => CatchVariablePattern.Matches(line).Select(m => m.Groups["name"].Value))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (catchVariables.Length == 0)
                continue;

            // `ex.Message`, `ex?.Message`, `ex.InnerException.Message`, `ex.InnerException?.Message`.
            var messageRead = new Regex(
                $@"\b(?:{string.Join('|', catchVariables.Select(Regex.Escape))})\b(?:\??\.InnerException)*\??\.Message\b",
                RegexOptions.Compiled);

            for (var i = 0; i < lines.Length; i++)
            {
                var code = StripLineComment(lines[i]);
                if (messageRead.IsMatch(code))
                {
                    var rel = Path.GetRelativePath(GetRepoRoot(), file);
                    violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        violations.Should().BeEmpty(
            "a caught exception's Message can carry framework detail, connection strings or PII and must " +
            "never be forwarded to a client. Pass the exception to a [LoggerMessage] method and return a " +
            "fixed message (see ClientErrorMessages). Violations:\n" +
            string.Join("\n", violations));
    }

    private static string StripLineComment(string line)
    {
        var index = line.IndexOf("//", StringComparison.Ordinal);
        return index < 0 ? line : line[..index];
    }

    private static IEnumerable<string> EnumerateApiCsFiles(string apiRoot) =>
        Directory.EnumerateFiles(apiRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !ContainsSegment(f, "obj") &&
                        !ContainsSegment(f, "bin") &&
                        !f.EndsWith(".g.cs", StringComparison.Ordinal));

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static bool ContainsSegment(string path, string segment) =>
        Normalize(path).Contains($"/{segment}/", StringComparison.Ordinal);

    private static string GetRepoRoot([CallerFilePath] string? callerFilePath = null)
    {
        // This file lives at <repoRoot>/tests/Architecture.Tests/ExceptionMessageInvariantsTests.cs
        if (string.IsNullOrEmpty(callerFilePath))
            throw new InvalidOperationException("CallerFilePath unavailable");

        var dir = new FileInfo(callerFilePath).Directory; // tests/Architecture.Tests
        return dir?.Parent?.Parent?.FullName
               ?? throw new DirectoryNotFoundException("Could not resolve repo root from caller file path.");
    }

    private static string GetApiRoot() => Path.Combine(GetRepoRoot(), "src", "Api");
}
