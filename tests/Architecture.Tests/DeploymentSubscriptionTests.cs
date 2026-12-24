using System.Diagnostics;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
///     Runs the infrastructure steps of <c>scripts/infra/deploy-environment.ps1</c> offline, from a
///     copy, against a fake Azure CLI. Nothing may be written until the CLI is confirmed to be on the
///     intended subscription, and every failed call must fail the run.
/// </summary>
public sealed partial class DeploymentSubscriptionTests : IDisposable
{
    // Fails calls matching FAKE_AZ_FAIL, and logs every call to FAKE_AZ_LOG.
    private const string FAKE_AZ = """
        $script:active = 'another-subscription'
        function global:az {
            $line = $args -join ' '
            Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value $line
            $global:LASTEXITCODE = 0
            if ($env:FAKE_AZ_FAIL -and $line -match $env:FAKE_AZ_FAIL) { $global:LASTEXITCODE = 1; return }
            switch -Regex ($line) {
                '^account set' { if (-not $env:FAKE_AZ_IGNORE_SET) { $global:active = $args[3] } }
                '^account show' { @{ id = ($global:active ?? 'another-subscription'); tenantId = $env:FAKE_AZ_TENANT; user = @{ name = 'tester' } } | ConvertTo-Json }
                '^group exists' { 'false' }
                '^deployment sub create' { '{ "properties": { "outputs": {} } }' }
            }
        }
        """;

    private static readonly string Root = FindRoot();
    private readonly string work = Directory.CreateTempSubdirectory("deploy-script-").FullName;

    private string Infra => Path.Combine(work, "scripts", "infra");

    private string LogFile => Path.Combine(work, "az.log");

    public DeploymentSubscriptionTests()
    {
        Directory.CreateDirectory(Infra);
        Directory.CreateDirectory(Path.Combine(work, "infra", "parameters"));
        foreach (var script in Directory.GetFiles(Path.Combine(Root, "scripts", "infra"), "*.ps1"))
            File.Copy(script, Path.Combine(Infra, Path.GetFileName(script)));
        foreach (var parameters in Directory.GetFiles(Path.Combine(Root, "infra", "parameters"), "*.bicepparam"))
            File.Copy(parameters, Path.Combine(work, "infra", "parameters", Path.GetFileName(parameters)));
        File.Copy(Path.Combine(Root, "infra", "main.bicep"), Path.Combine(work, "infra", "main.bicep"));
        File.WriteAllText(Path.Combine(work, "fake-az.ps1"), FAKE_AZ);
    }

    public void Dispose() => Directory.Delete(work, true);

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Every_resource_call_names_the_confirmed_subscription(string environment)
    {
        var run = await Deploy(environment);

        run.ExitCode.Should().Be(0, run.Output);
        run.Output.Should().Contain($"Resource Group: raj-financial-{environment}-rg");
        var resourceCalls = run.Calls.Where(c => ResourceCall().IsMatch(c)).ToArray();
        resourceCalls.Should().HaveCount(3)
            .And.OnlyContain(c => c.Contains($"--subscription {Subscription(environment)}"));
        Array.FindIndex(run.Calls, c => c.StartsWith("account show", StringComparison.Ordinal) && c.Contains("json"))
            .Should().BeLessThan(Array.IndexOf(run.Calls, resourceCalls[0]));
    }

    [Theory]
    [InlineData("^account set", false)]
    [InlineData("^account (set|show --output)", false)]
    [InlineData(null, true)]
    public async Task Unconfirmed_subscription_stops_before_any_write(string? failing, bool ignoreSet)
    {
        var run = await Deploy("prod", failing, ignoreSet);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().NotContain(c => ResourceCall().IsMatch(c));
    }

    [Theory]
    [InlineData("^group exists")]
    [InlineData("^group create")]
    [InlineData("^deployment sub create")]
    public async Task Failing_call_fails_the_deployment(string failing)
    {
        var run = await Deploy("prod", failing);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().MatchRegex(failing);
        run.Output.Should().NotContain("Deployment Complete");
    }

    [Fact]
    public async Task Failing_database_access_step_fails_the_deployment()
    {
        await File.WriteAllTextAsync(Path.Combine(Infra, "configure-sql-access.ps1"),
            "param($Environment, $SubscriptionId)\nexit 1\n");

        var run = await Deploy("prod", skipSql: false);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Deployment Complete");
    }

    private sealed record Result(int ExitCode, string Output, string[] Calls);

    private async Task<Result> Deploy(string environment, string? failing = null, bool ignoreSet = false,
        bool skipSql = true)
    {
        await File.WriteAllTextAsync(LogFile, "");
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     $". '{Path.Combine(work, "fake-az.ps1")}'; & '{Path.Combine(Infra, "deploy-environment.ps1")}' " +
                     $"-Environment {environment} -SkipEntra {(skipSql ? "-SkipSqlAccess" : "")}"
                 })
            start.ArgumentList.Add(argument);
        start.Environment["FAKE_AZ_LOG"] = LogFile;
        start.Environment["FAKE_AZ_FAIL"] = failing ?? "";
        start.Environment["FAKE_AZ_IGNORE_SET"] = ignoreSet ? "1" : "";
        start.Environment["FAKE_AZ_TENANT"] = ScriptSetting(environment, "SubscriptionTenantId");
        // Not a secret: the script only checks that a value of this length is present.
        start.Environment[$"AI_MERCHANT_HASH_SECRET_{environment.ToUpperInvariant()}"] = new string('x', 40);
        start.Environment["NO_COLOR"] = "1";

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);

        return new Result(process.ExitCode, output + await errors, await File.ReadAllLinesAsync(LogFile));
    }

    private static string Subscription(string environment) => ScriptSetting(environment, "SubscriptionId");

    private static string ScriptSetting(string environment, string name) =>
        Regex.Match(File.ReadAllText(Path.Combine(Root, "scripts", "infra", "deploy-environment.ps1")),
            $@"(?s)\b{environment} = @\{{.*?\b{name} = ""([^""]+)""").Groups[1].Value;

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "infra", "main.bicep")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }

    [GeneratedRegex("^(group|deployment) ")]
    private static partial Regex ResourceCall();
}
