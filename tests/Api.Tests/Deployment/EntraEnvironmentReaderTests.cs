using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Deployment;

/// <summary>The shared reader that the Entra scripts use: <c>scripts/infra/entra-environment.ps1</c>.</summary>
public sealed class EntraEnvironmentReaderTests : IDisposable
{
    private readonly string work = Directory.CreateTempSubdirectory("entra-reader-").FullName;

    public void Dispose() => Directory.Delete(work, true);

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Script_reader_returns_the_parameter_file_values(string environment)
    {
        var parameters = await File.ReadAllTextAsync(
            Path.Join(ScriptRunner.Root, "infra", "parameters", $"{environment}.bicepparam"));
        string Value(string name) => Regex.Match(parameters, $"(?m)^param {name} = '([^']+)'").Groups[1].Value;

        var run = await ScriptRunner.Run(work,
            $". '{Path.Join(ScriptRunner.Root, "scripts", "infra", "entra-environment.ps1")}'; " +
            $"Get-EntraEnvironment -Environment {environment} | ConvertTo-Json");

        run.ExitCode.Should().Be(0, run.Output);
        using var result = JsonDocument.Parse(run.Output);
        result.RootElement.GetProperty("TenantId").GetString().Should().NotBeEmpty()
            .And.Be(Value("entraExternalIdTenantId"));
        result.RootElement.GetProperty("ApiClientId").GetString().Should().NotBeEmpty()
            .And.Be(Value("entraExternalIdClientId"));
        result.RootElement.GetProperty("RoleGuids").EnumerateObject()
            .ToDictionary(r => r.Name, r => r.Value.GetString()!)
            .Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["Client"] = Value("appRoleClient"),
                ["Administrator"] = Value("appRoleAdministrator"),
                ["Advisor"] = Value("appRoleAdvisor"),
            });
    }
}
