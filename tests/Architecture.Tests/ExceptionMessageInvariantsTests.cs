using System.Runtime.CompilerServices;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Enforces the client-facing error-message contract (AB#1234, OWASP A10:2025): nothing derived
/// from a caught exception's detail may reach a client.
///
/// <list type="bullet">
///   <item>The message of a domain exception (<c>NotFoundException</c>, <c>ValidationException</c>,
///         <c>ConflictException</c>, <c>BusinessRuleException</c>, <c>RateLimitedException</c>) is
///         client-facing text written by our own code. 401, 403 and 5xx responses use fixed
///         messages from <c>ClientErrorMessages</c> whatever the exception says.</item>
///   <item>A caught exception (framework, driver or inner exception) can carry type names,
///         connection details or stack data. No catch clause under <c>src/Api/</c> may read its
///         <c>Message</c>, <c>StackTrace</c>, <c>Data</c> or <c>Source</c>, call its
///         <c>ToString()</c>, or turn it into text; pass the exception itself to a
///         <c>[LoggerMessage]</c> method instead, and give the client a fixed message.</item>
///   <item>In <c>ExceptionMiddleware</c> only, reads inside the arguments of its <c>Log*</c> calls
///         are allowed.</item>
/// </list>
/// <see cref="CaughtExceptionDetailScanner"/> documents what the syntax scan tracks and its
/// blind spots.
/// </summary>
public class ExceptionMessageInvariantsTests
{
    private const string EXCEPTION_MIDDLEWARE_FILE = "Middleware/Exception/ExceptionMiddleware.cs";

    /// <summary>
    /// A floor well below the API's catch-clause count, so a broken file walk or an empty source
    /// tree fails the test instead of passing it vacuously.
    /// </summary>
    private const int MINIMUM_CATCH_CLAUSES = 50;

    [Fact]
    public void CaughtExceptionDetail_ShouldNotBeReadOrFormattedInApiCatchClauses()
    {
        var repoRoot = GetRepoRoot();
        var scans = EnumerateApiCsFiles(Path.Combine(repoRoot, "src", "Api"))
            .Select(file => CaughtExceptionDetailScanner.Scan(
                File.ReadAllText(file),
                Normalize(Path.GetRelativePath(repoRoot, file)),
                allowLoggingCalls: Normalize(file).EndsWith(EXCEPTION_MIDDLEWARE_FILE, StringComparison.Ordinal)))
            .ToList();

        scans.Sum(scan => scan.CatchClauses).Should().BeGreaterThan(MINIMUM_CATCH_CLAUSES,
            "the scan must actually see the API's catch clauses");

        var violations = scans.SelectMany(scan => scan.Findings).Select(finding => finding.ToString()).ToList();
        violations.Should().BeEmpty(
            "a caught exception's detail can carry framework detail, connection strings or PII and must " +
            "never be forwarded to a client. Pass the exception to a [LoggerMessage] method and return a " +
            "fixed message (see ClientErrorMessages). Violations:\n" +
            string.Join("\n", violations));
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
}
