using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
///     Every deployed Function app states its environment explicitly, and none of them is
///     Development.
/// </summary>
public class DeploymentEnvironmentInvariantsTests
{
    private const string PARAMETER = "functionsEnvironment";

    private static string Read(params string[] path) => ReadFromRoot(["infra", .. path]);

    private static string ReadFromRoot(params string[] path)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. path]);
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
        }

        throw new FileNotFoundException($"{string.Join('/', path)} not found above the test output.");
    }

    [Theory]
    [InlineData("main.bicep")]
    [InlineData("modules/functions.bicep")]
    public void Templates_allow_only_non_Development_values_and_default_to_Production(string template)
    {
        var declaration = Regex.Match(
            Read(template.Split('/')),
            $@"@allowed\(\[\s*'Production'\s*'Dev'\s*\]\)\s*param {PARAMETER} string = 'Production'");

        declaration.Success.Should().BeTrue();
    }

    [Fact]
    public void Function_app_setting_comes_from_the_parameter()
    {
        Read("modules", "functions.bicep").Should().MatchRegex(
            $@"name: 'AZURE_FUNCTIONS_ENVIRONMENT'\s*value: {PARAMETER}\s");
        Read("main.bicep").Should().MatchRegex($@"{PARAMETER}: {PARAMETER}\s");
    }

    [Theory]
    [InlineData("dev.bicepparam", "Dev")]
    [InlineData("prod.bicepparam", "Production")]
    public void Each_environment_states_its_value(string file, string expected)
    {
        Read("parameters", file).Should().MatchRegex($@"param {PARAMETER} = '{expected}'");
    }

    [Fact]
    public void Committed_ARM_template_sets_the_app_setting()
    {
        Read("main.json").Should().Contain("AZURE_FUNCTIONS_ENVIRONMENT");
    }

    [Fact]
    public void Startup_refuses_Development_on_App_Service_before_configuring_the_app()
    {
        ReadFromRoot("src", "Api", "Program.cs").Should().MatchRegex(
            @"(?m)^var builder = FunctionsApplication\.CreateBuilder\(args\);\s+" +
            @"^HostEnvironmentGuard\.RefuseDevelopmentOnAppService\(\s*builder\.Environment,");
    }
}
