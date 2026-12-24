using System.Diagnostics;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Api.Tests.Deployment;

/// <summary>
///     Runs the infrastructure steps of <c>scripts/infra/deploy-environment.ps1</c> offline, from a
///     copy, against a fake Azure CLI. Nothing may be written until the CLI is confirmed to be on the
///     intended subscription, and every failed call must fail the run.
/// </summary>
public sealed partial class DeploymentSubscriptionTests : IDisposable
{
    // Fails calls matching FAKE_AZ_FAIL, and logs every call to FAKE_AZ_LOG. A call that names no
    // output format gets FAKE_AZ_DEFAULT_OUTPUT, like the CLI's core.output setting.
    private const string FAKE_AZ = """
        $script:active = 'another-subscription'
        function global:az {
            $line = $args -join ' '
            Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value $line
            $global:LASTEXITCODE = 0
            if ($env:FAKE_AZ_FAIL -and $line -match $env:FAKE_AZ_FAIL) { $global:LASTEXITCODE = 1; return }
            $format = if ($line -match '(--output|-o) (\S+)') { $Matches[2] } else { $env:FAKE_AZ_DEFAULT_OUTPUT }
            $result = switch -Regex ($line) {
                '^account set' { if (-not $env:FAKE_AZ_IGNORE_SET) { $global:active = $args[3] }; break }
                '^account show --query user\.name' { 'tester'; break }
                '^account show' { @{ id = ($global:active ?? 'another-subscription'); tenantId = $env:FAKE_AZ_TENANT; user = @{ name = 'tester' } } | ConvertTo-Json; break }
                '^group exists' { 'false'; break }
                '^deployment sub create' { '{ "properties": { "outputs": {} } }'; break }
            }
            if (-not $result -or $format -eq 'none') { return }
            if ($format -eq 'table') { 'Result'; '--------'; return }
            $result
        }
        """;

    private static readonly string Root = FindRoot();
    private readonly string work = Directory.CreateTempSubdirectory("deploy-script-").FullName;

    private string Infra => Path.Join(work, "scripts", "infra");

    private string LogFile => Path.Join(work, "az.log");

    public DeploymentSubscriptionTests()
    {
        Directory.CreateDirectory(Infra);
        Directory.CreateDirectory(Path.Join(work, "infra", "parameters"));
        foreach (var script in Directory.GetFiles(Path.Join(Root, "scripts", "infra"), "*.ps1"))
            File.Copy(script, Path.Join(Infra, Path.GetFileName(script)));
        foreach (var parameters in Directory.GetFiles(Path.Join(Root, "infra", "parameters"), "*.bicepparam"))
            File.Copy(parameters, Path.Join(work, "infra", "parameters", Path.GetFileName(parameters)));
        File.Copy(Path.Join(Root, "infra", "main.bicep"), Path.Join(work, "infra", "main.bicep"));
        File.WriteAllText(Path.Join(work, "fake-az.ps1"), FAKE_AZ);
    }

    public void Dispose() => Directory.Delete(work, true);

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Every_resource_call_names_the_confirmed_subscription(string environment)
    {
        var run = await Deploy(environment);

        run.ExitCode.Should().Be(0, run.Output);
        var resourceCalls = run.Calls.Where(c => ResourceCall().IsMatch(c)).ToArray();
        resourceCalls.Should().HaveCount(3)
            .And.OnlyContain(c => c.Contains($"--subscription {Subscription(environment)}"));
        Array.IndexOf(run.Calls, "account show --output json")
            .Should().BeInRange(0, Array.IndexOf(run.Calls, resourceCalls[0]) - 1);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("none")]
    public async Task Default_output_format_of_the_user_does_not_change_the_deployment(string format)
    {
        var run = await Deploy("prod", defaultOutput: format);

        run.ExitCode.Should().Be(0, run.Output);
        run.Calls.Where(c => ResourceCall().IsMatch(c)).Should().HaveCount(3);
    }

    [Theory]
    [InlineData("^account set", false, null, "^account set ")]
    [InlineData("^account show --output", false, null, "^account show --output ")]
    [InlineData(null, true, null, "^account show --output ")]
    [InlineData(null, false, "00000000-0000-0000-0000-000000000000", "^account show --output ")]
    public async Task Unconfirmed_subscription_stops_before_any_resource_call(
        string? failing, bool ignoreSet, string? tenant, string lastCall)
    {
        var run = await Deploy("prod", failing, ignoreSet, tenant: tenant);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().MatchRegex(lastCall);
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
        await File.WriteAllTextAsync(Path.Join(Infra, "configure-sql-access.ps1"),
            "param($Environment, $SubscriptionId)\nexit 1\n");

        var run = await Deploy("prod", skipSql: false);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Deployment Complete");
    }

    private sealed record Result(int ExitCode, string Output, string[] Calls);

    private async Task<Result> Deploy(string environment, string? failing = null, bool ignoreSet = false,
        bool skipSql = true, string? tenant = null, string defaultOutput = "json")
    {
        await File.WriteAllTextAsync(LogFile, "");
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     // Stop, so a fake that fails to load can never fall through to the real CLI.
                     $"$ErrorActionPreference = 'Stop'; . '{Path.Join(work, "fake-az.ps1")}'; & '{Path.Join(Infra, "deploy-environment.ps1")}' " +
                     $"-Environment {environment} -SkipEntra {(skipSql ? "-SkipSqlAccess" : "")}"
                 })
            start.ArgumentList.Add(argument);
        start.Environment["FAKE_AZ_LOG"] = LogFile;
        start.Environment["FAKE_AZ_FAIL"] = failing ?? "";
        start.Environment["FAKE_AZ_IGNORE_SET"] = ignoreSet ? "1" : "";
        start.Environment["FAKE_AZ_TENANT"] = tenant ?? ScriptSetting(environment, "SubscriptionTenantId");
        start.Environment["FAKE_AZ_DEFAULT_OUTPUT"] = defaultOutput;
        // Not a secret: the script only checks that a value of this length is present.
        start.Environment[$"AI_MERCHANT_HASH_SECRET_{environment.ToUpperInvariant()}"] = new string('x', 40);
        start.Environment["NO_COLOR"] = "1";

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            // A pipe read may ignore its token, so the wait for both reads is cancelled too.
            await Task.WhenAll(output, errors).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The deployment script did not finish in time.");
        }

        return new Result(process.ExitCode, await output + await errors, await File.ReadAllLinesAsync(LogFile));
    }

    private static string Subscription(string environment) => ScriptSetting(environment, "SubscriptionId");

    private static string ScriptSetting(string environment, string name) =>
        Regex.Match(File.ReadAllText(Path.Join(Root, "scripts", "infra", "deploy-environment.ps1")),
            $@"(?s)\b{environment} = @\{{.*?\b{name} = ""([^""]+)""").Groups[1].Value;

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Join(dir.FullName, "infra", "main.bicep")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }

    [GeneratedRegex("^(group|deployment) ")]
    private static partial Regex ResourceCall();
}
