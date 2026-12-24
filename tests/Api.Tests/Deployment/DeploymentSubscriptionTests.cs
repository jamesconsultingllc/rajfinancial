using System.Diagnostics;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Api.Tests.Deployment;

/// <summary>
///     Runs <c>scripts/infra/deploy-environment.ps1</c>'s infrastructure steps and
///     <c>configure-sql-access.ps1</c> offline, from a copy, against a fake Azure CLI. Nothing may be
///     looked up or written until the CLI is confirmed to be on the intended subscription, and every
///     failed call must fail the run.
/// </summary>
public sealed partial class DeploymentSubscriptionTests : IDisposable
{
    // Fails calls matching FAKE_AZ_FAIL, and logs every call to FAKE_AZ_LOG. A call that names no
    // output format gets FAKE_AZ_DEFAULT_OUTPUT, like the CLI's core.output setting. Calls matching
    // FAKE_AZ_EMPTY or FAKE_AZ_GARBLED succeed with no answer or with text that is not JSON.
    private const string FAKE_AZ = """
        $global:active = if ($env:FAKE_AZ_ACTIVE) { $env:FAKE_AZ_ACTIVE } else { 'another-subscription' }
        function global:az {
            $line = $args -join ' '
            Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value $line
            $global:LASTEXITCODE = 0
            if ($env:FAKE_AZ_FAIL -and $line -match $env:FAKE_AZ_FAIL) { $global:LASTEXITCODE = 1; return }
            if ($env:FAKE_AZ_EMPTY -and $line -match $env:FAKE_AZ_EMPTY) { return }
            if ($env:FAKE_AZ_GARBLED -and $line -match $env:FAKE_AZ_GARBLED) { return 'WARNING: not JSON' }
            $format = if ($line -match '(--output|-o) (\S+)') { $Matches[2] } else { $env:FAKE_AZ_DEFAULT_OUTPUT }
            $result = switch -Regex ($line) {
                '^account set' { if (-not $env:FAKE_AZ_IGNORE_SET) { $global:active = $args[3] }; break }
                '^account show --query user\.name' { 'tester'; break }
                '^account show' { @{ id = $global:active; tenantId = $env:FAKE_AZ_TENANT; user = @{ name = 'tester' } } | ConvertTo-Json; break }
                '^group exists' { 'false'; break }
                '^deployment sub create' { '{ "properties": { "outputs": {} } }'; break }
                '^sql server show' { '{ "fullyQualifiedDomainName": "sql.invalid" }'; break }
                '^account get-access-token' { 'fake-token'; break }
            }
            if (-not $result -or $format -eq 'none') { return }
            if ($format -eq 'table') { 'Result'; '--------'; return }
            $result
        }
        function global:winget { Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value "winget $($args -join ' ')" }
        if ($env:FAKE_SQLCMD -ne 'missing') {
            function global:sqlcmd {
                Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value 'sqlcmd'
                $global:LASTEXITCODE = 0
            }
        }
        """;

    private const string OTHER_ID = "00000000-0000-0000-0000-000000000000";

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
            .And.OnlyContain(c => c.Contains($"--subscription {Subscription}"));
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
    [InlineData(null, false, OTHER_ID, "^account show --output ")]
    public async Task Unconfirmed_subscription_stops_before_any_resource_call(
        string? failing, bool ignoreSet, string? tenant, string lastCall)
    {
        var run = await Deploy("prod", failing, ignoreSet, tenant: tenant);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().MatchRegex(lastCall);
        run.Calls.Should().NotContain(c => ResourceCall().IsMatch(c));
    }

    [Theory]
    [InlineData("^account show --query", null)]
    [InlineData("^account show --output", null)]
    [InlineData("^group exists", null)]
    [InlineData("^deployment sub create", null)]
    [InlineData(null, "^account show --output")]
    [InlineData(null, "^group exists")]
    [InlineData(null, "^deployment sub create")]
    public async Task Unusable_answer_from_a_successful_call_fails_the_deployment(string? empty, string? garbled)
    {
        var run = await Deploy("prod", empty: empty, garbled: garbled);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().MatchRegex(empty ?? garbled!);
        run.Output.Should().NotContain("Deployment Complete");
    }

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Database_access_script_looks_up_only_in_the_confirmed_subscription(string environment)
    {
        var run = await ConfigureSqlAccess(environment);

        run.ExitCode.Should().Be(0, run.Output);
        run.Calls.Should().HaveCount(4);
        run.Calls[0].Should().Be("account show --output json");
        run.Calls[1].Should().StartWith("sql server show ").And.Contain($"--subscription {Subscription}");
        run.Calls[2].Should().StartWith("account get-access-token ").And
            .Contain($"--subscription {Subscription}");
        run.Calls[3].Should().Be("sqlcmd");
    }

    [Theory]
    [InlineData(OTHER_ID, null, null, null, null)]
    [InlineData(null, OTHER_ID, null, null, null)]
    [InlineData(null, null, "^account show", null, null)]
    [InlineData(null, null, null, "^account show", null)]
    [InlineData(null, null, null, null, "^account show")]
    public async Task Database_access_script_stops_when_the_subscription_is_not_confirmed(
        string? subscription, string? tenant, string? failing, string? empty, string? garbled)
    {
        // sqlcmd is missing, so a script that went on to install it would call winget.
        var run = await ConfigureSqlAccess("prod", subscription, tenant, failing, empty, garbled, "missing");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().Equal("account show --output json");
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
            "param($Environment)\nexit 1\n");

        var run = await Deploy("prod", skipSql: false);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Deployment Complete");
    }

    private sealed record Result(int ExitCode, string Output, string[] Calls);

    private Task<Result> Deploy(string environment, string? failing = null, bool ignoreSet = false,
        bool skipSql = true, string? tenant = null, string defaultOutput = "json", string? empty = null,
        string? garbled = null) =>
        Run(environment,
            $"& '{Path.Join(Infra, "deploy-environment.ps1")}' -Environment {environment} -SkipEntra " +
            $"{(skipSql ? "-SkipSqlAccess" : "")}",
            new()
            {
                ["FAKE_AZ_FAIL"] = failing,
                ["FAKE_AZ_EMPTY"] = empty,
                ["FAKE_AZ_GARBLED"] = garbled,
                ["FAKE_AZ_IGNORE_SET"] = ignoreSet ? "1" : null,
                ["FAKE_AZ_TENANT"] = tenant ?? Tenant,
                ["FAKE_AZ_DEFAULT_OUTPUT"] = defaultOutput,
            });

    private Task<Result> ConfigureSqlAccess(string environment, string? subscription = null,
        string? tenant = null, string? failing = null, string? empty = null, string? garbled = null,
        string? sqlcmd = null) =>
        Run(environment,
            $"& '{Path.Join(Infra, "configure-sql-access.ps1")}' -Environment {environment}",
            new()
            {
                ["FAKE_AZ_ACTIVE"] = subscription ?? Subscription,
                ["FAKE_AZ_TENANT"] = tenant ?? Tenant,
                ["FAKE_AZ_FAIL"] = failing,
                ["FAKE_AZ_EMPTY"] = empty,
                ["FAKE_AZ_GARBLED"] = garbled,
                ["FAKE_SQLCMD"] = sqlcmd,
            });

    private async Task<Result> Run(string environment, string command, Dictionary<string, string?> settings)
    {
        await File.WriteAllTextAsync(LogFile, "");
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     // Stop, so a fake that fails to load can never fall through to the real CLI.
                     $"$ErrorActionPreference = 'Stop'; . '{Path.Join(work, "fake-az.ps1")}'; {command}"
                 })
            start.ArgumentList.Add(argument);
        foreach (var (name, value) in settings)
            start.Environment[name] = value;
        start.Environment["FAKE_AZ_LOG"] = LogFile;
        // Even a mistake cannot reach a real tool or sign-in: nothing is on the path, and the Azure
        // CLI would find an empty profile.
        start.Environment["PATH"] = work;
        start.Environment["AZURE_CONFIG_DIR"] = Directory.CreateDirectory(Path.Join(work, "azure")).FullName;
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

    private static string Subscription => SubscriptionSetting("Id");

    private static string Tenant => SubscriptionSetting("TenantId");

    private static string SubscriptionSetting(string name) =>
        Regex.Match(File.ReadAllText(Path.Join(Root, "scripts", "infra", "azure-subscription.ps1")),
            $@"\b{name}\s*= ""([^""]+)""").Groups[1].Value;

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
