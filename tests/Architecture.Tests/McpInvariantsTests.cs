using System.Runtime.CompilerServices;

namespace RajFinancial.Architecture.Tests;

/// <summary>
///     The MCP token is for one check only: nothing that runs after admission, and no tool, reads the
///     request's <c>Authorization</c> header, so it cannot be kept, logged or passed on.
/// </summary>
public class McpInvariantsTests
{
    // Admission reads the header; the transport removes it before the SDK runs.
    private static readonly string[] MayNameTheHeader =
    [
        "Services/Mcp/McpAdmission.cs",
        "Services/Mcp/McpTransport.cs",
    ];

    [Fact]
    public void Only_admission_reads_the_token_of_an_MCP_call()
    {
        var api = ApiRoot();
        string[] folders =
        [
            Path.Combine("Services", "Mcp"), Path.Combine("Middleware", "Mcp"), Path.Combine("Functions", "Mcp"),
            Path.Combine("Services", "Ai", "Tools"),
        ];
        var files = folders
            .SelectMany(folder => Directory.GetFiles(Path.Combine(api, folder), "*.cs", SearchOption.AllDirectories))
            .ToList();
        files.Should().NotBeEmpty();

        var naming = files
            .Where(file => File.ReadAllText(file).Contains("Authorization", StringComparison.Ordinal)
                           && File.ReadLines(file).Any(NamesTheHeader))
            .Select(file => Path.GetRelativePath(api, file).Replace('\\', '/'))
            .ToList();

        naming.Should().BeEquivalentTo(MayNameTheHeader);
        File.ReadAllText(Path.Combine(api, "Services", "Mcp", "McpTransport.cs"))
            .Should().Contain("Headers.Remove(HeaderNames.Authorization)")
            .And.NotContain("Headers.Authorization");
    }

    [Fact]
    public void The_MCP_routes_leave_the_pipeline_after_exception_handling_and_before_sign_in()
    {
        File.ReadAllText(Path.Combine(ApiRoot(), "Program.cs")).Should().MatchRegex(
            @"(?m)^builder\.UseMiddleware<ExceptionMiddleware>\(\);\s+(?:^//.*\s+)*" +
            @"^builder\.UseMiddleware<McpMiddleware>\(\);\s+" +
            @"^builder\.UseMiddleware<AuthenticationMiddleware>\(\);");
    }

    private static bool NamesTheHeader(string line) =>
        line.Contains("Headers.Authorization", StringComparison.Ordinal)
        || line.Contains("HeaderNames.Authorization", StringComparison.Ordinal)
        || line.Contains("[\"Authorization\"]", StringComparison.Ordinal);

    private static string ApiRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", "Api"));
}
