using System.Text.RegularExpressions;
using AwesomeAssertions;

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
            # The real CLI prints the what-if preview itself, whatever the output format.
            if ($line -match '^deployment sub what-if') { return 'WHAT-IF-PREVIEW' }
            $format = if ($line -match '(--output|-o) (\S+)') { $Matches[2] } else { $env:FAKE_AZ_DEFAULT_OUTPUT }
            $result = switch -Regex ($line) {
                '^account set' { if (-not $env:FAKE_AZ_IGNORE_SET) { $global:active = $args[3] }; break }
                '^account show --query user\.name' { 'tester'; break }
                '^account show' { @{ id = $global:active; tenantId = $env:FAKE_AZ_TENANT; user = @{ name = 'tester' } } | ConvertTo-Json; break }
                '^group exists' { 'false'; break }
                '^deployment sub create' { '{ "properties": { "outputs": {} } }'; break }
                '^sql server show' { '{ "fullyQualifiedDomainName": "sql.invalid" }'; break }
            }
            if (-not $result -or $format -eq 'none') { return }
            if ($format -eq 'table') { 'Result'; '--------'; return }
            $result
        }
        function global:winget { Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value "winget $($args -join ' ')" }
        # Only the current (Go) sqlcmd knows --version.
        if ($env:FAKE_SQLCMD -ne 'missing') {
            function global:sqlcmd {
                if ($args[0] -ne '--version') { Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value 'sqlcmd' }
                $global:LASTEXITCODE = if ($env:FAKE_SQLCMD -eq 'legacy' -and $args[0] -eq '--version') { 1 } else { 0 }
            }
        }
        """;

    private const string OTHER_ID = "00000000-0000-0000-0000-000000000000";

    private static readonly string Root = ScriptRunner.Root;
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
        run.Output.Should().Contain($"Resource Group: raj-financial-{environment}-rg");
        var resourceCalls = run.Calls.Where(c => ResourceCall().IsMatch(c)).ToArray();
        // Production is previewed with what-if before it is changed.
        resourceCalls.Should().HaveCount(environment == "prod" ? 4 : 3)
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
        run.Calls.Where(c => ResourceCall().IsMatch(c)).Should().HaveCount(4);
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
    [InlineData("^account show --query", null, "Not logged into Azure CLI")]
    [InlineData("^account show --output", null, null)]
    [InlineData("^group exists", null, null)]
    [InlineData("^deployment sub create", null, "The deployment answered with no result")]
    [InlineData(null, "^account show --output", null)]
    [InlineData(null, "^group exists", null)]
    [InlineData(null, "^deployment sub create", null)]
    public async Task Unusable_answer_from_a_successful_call_fails_the_deployment(
        string? empty, string? garbled, string? message)
    {
        var run = await Deploy("prod", empty: empty, garbled: garbled);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().MatchRegex(empty ?? garbled!);
        run.Output.Should().NotContain("Deployment Complete");
        if (message is not null)
            run.Output.Should().Contain(message);
    }

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Database_access_script_looks_up_only_in_the_confirmed_subscription(string environment)
    {
        var run = await ConfigureSqlAccess(environment);

        run.ExitCode.Should().Be(0, run.Output);
        run.Calls.Should().HaveCount(3);
        run.Calls[0].Should().Be("account show --output json");
        run.Calls[1].Should().StartWith("sql server show ").And.Contain($"--subscription {Subscription}");
        run.Calls[2].Should().Be("sqlcmd");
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
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Deployment_runs_the_real_database_access_script(string environment)
    {
        var run = await Deploy(environment, skipSql: false);

        run.ExitCode.Should().Be(0, run.Output);
        run.Output.Should().ContainAll("SQL Access Configured", "Deployment Complete");
        run.Calls.Should().Contain("sqlcmd")
            .And.Contain(c => c.StartsWith("sql server show ") && c.Contains($"--subscription {Subscription}"));
    }

    [Fact]
    public async Task Production_infrastructure_is_only_previewed_without_the_apply_switch()
    {
        var run = await Deploy("prod", apply: false);

        run.ExitCode.Should().Be(0, run.Output);
        run.Calls.Should().Contain(c => c.StartsWith("deployment sub what-if"))
            .And.NotContain(c => c.StartsWith("deployment sub create") || c.StartsWith("group create"));
        run.Output.Should().ContainAll("WHAT-IF-PREVIEW", "check-production-settings", "-Apply")
            .And.NotContain("Deployment Complete");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Blank_preview_stops_before_production_is_changed(bool apply)
    {
        var run = await Deploy("prod", empty: "^deployment sub what-if", apply: apply);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls[^1].Should().StartWith("deployment sub what-if ");
        run.Calls.Should().NotContain(c => c.StartsWith("deployment sub create") || c.StartsWith("group create"));
        run.Output.Should().Contain("What-if printed nothing").And.NotContain("Review the changes above");
    }

    [Fact]
    public async Task Production_is_previewed_before_it_is_changed()
    {
        var run = await Deploy("prod");

        var preview = Array.FindIndex(run.Calls, c => c.StartsWith("deployment sub what-if"));
        preview.Should().BeGreaterThan(-1).And.BeLessThan(
            Array.FindIndex(run.Calls, c => c.StartsWith("group create")));
        run.Output.Should().Contain("WHAT-IF-PREVIEW");
    }

    [Theory]
    [InlineData("dev")]
    [InlineData("prod")]
    public async Task Old_sqlcmd_stops_the_deployment_before_any_write(string environment)
    {
        var run = await Deploy(environment, skipSql: false, sqlcmd: "legacy");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().NotContain(c => ResourceCall().IsMatch(c));
        run.Output.Should().Contain("-SkipSqlAccess");
    }

    [Fact]
    public async Task Old_sqlcmd_does_not_matter_when_database_access_is_skipped()
    {
        var run = await Deploy("dev", sqlcmd: "legacy");

        run.ExitCode.Should().Be(0, run.Output);
    }

    [Fact]
    public async Task Database_access_script_refuses_an_old_sqlcmd()
    {
        var run = await ConfigureSqlAccess("dev", sqlcmd: "legacy");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().Equal("account show --output json");
        run.Output.Should().Contain("-SkipSqlAccess");
    }

    [Theory]
    [InlineData("^deployment sub what-if")]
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
        string? garbled = null, bool apply = true, string? sqlcmd = null) =>
        Run(environment,
            $"& '{Path.Join(Infra, "deploy-environment.ps1")}' -Environment {environment} -SkipEntra " +
            $"{(skipSql ? "-SkipSqlAccess" : "")} {(apply && environment == "prod" ? "-Apply" : "")}",
            new()
            {
                ["FAKE_AZ_FAIL"] = failing,
                ["FAKE_AZ_EMPTY"] = empty,
                ["FAKE_AZ_GARBLED"] = garbled,
                ["FAKE_AZ_IGNORE_SET"] = ignoreSet ? "1" : null,
                ["FAKE_AZ_TENANT"] = tenant ?? Tenant,
                ["FAKE_AZ_DEFAULT_OUTPUT"] = defaultOutput,
                ["FAKE_SQLCMD"] = sqlcmd,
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
        settings["FAKE_AZ_LOG"] = LogFile;
        // Not a secret: the script only checks that a value of this length is present.
        settings[$"AI_MERCHANT_HASH_SECRET_{environment.ToUpperInvariant()}"] = new string('x', 40);

        var run = await ScriptRunner.Run(work, command, Path.Join(work, "fake-az.ps1"), settings);

        return new Result(run.ExitCode, run.Output, await File.ReadAllLinesAsync(LogFile));
    }

    private static string Subscription => SubscriptionSetting("Id");

    private static string Tenant => SubscriptionSetting("SubscriptionTenantId");

    private static string SubscriptionSetting(string name) =>
        Regex.Match(File.ReadAllText(Path.Join(Root, "scripts", "infra", "azure-subscription.ps1")),
            $@"\b{name}\s*= ""([^""]+)""").Groups[1].Value;

    [GeneratedRegex("^(group|deployment) ")]
    private static partial Regex ResourceCall();
}
