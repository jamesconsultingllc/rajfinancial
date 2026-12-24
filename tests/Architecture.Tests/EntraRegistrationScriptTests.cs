using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
///     Runs the Entra scripts in <c>scripts/infra</c> offline, from a copy of them, against the fake
///     Azure CLI in <c>Scripts/fake-az.ps1</c>. They run against app registrations that carry
///     hand-made changes, so they must add to what is there and never replace it.
/// </summary>
public sealed partial class EntraRegistrationScriptTests : IDisposable
{
    private const string DEV = "dev";
    private const string PROD = "prod";
    private const string GRAPH_APP_ID = "00000003-0000-0000-c000-000000000000";
    private const string HAND_ROLE = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string HAND_SCOPE = "aaaaaaaa-0000-0000-0000-000000000002";
    private const string HAND_PERMISSION = "aaaaaaaa-0000-0000-0000-000000000003";
    private const string HAND_REDIRECT = "https://hand-added.example/callback";
    private const string OTHER_ID = "aaaaaaaa-0000-0000-0000-000000000009";

    private static readonly string Root = FindRoot();
    private readonly string work = Directory.CreateTempSubdirectory("entra-scripts-").FullName;

    private string StateFile => Path.Combine(work, "state.json");

    private string LogFile => Path.Combine(work, "az.log");

    public EntraRegistrationScriptTests()
    {
        Directory.CreateDirectory(Path.Combine(work, "scripts", "infra"));
        Directory.CreateDirectory(Path.Combine(work, "infra", "parameters"));
        foreach (var script in Directory.GetFiles(Path.Combine(Root, "scripts", "infra"), "*.ps1"))
            File.Copy(script, Path.Combine(work, "scripts", "infra", Path.GetFileName(script)));
        File.Copy(Path.Combine(Root, "scripts", "add-entra-federated-credentials.ps1"),
            Path.Combine(work, "scripts", "add-entra-federated-credentials.ps1"));
        foreach (var parameters in Directory.GetFiles(Path.Combine(Root, "infra", "parameters"), "*.bicepparam"))
            File.Copy(parameters, Path.Combine(work, "infra", "parameters", Path.GetFileName(parameters)));
    }

    public void Dispose() => Directory.Delete(work, true);

    [Fact]
    public async Task Hand_made_entries_survive_and_missing_ones_are_added()
    {
        var state = EmptyTenant(DEV);
        await Register(DEV, state, "-CreateRecordedApps");
        var tenant = ReadState();
        var api = App(tenant, "rajfinancial-api-dev");
        var spa = App(tenant, "rajfinancial-spa-dev");
        api["appRoles"]!.AsArray().Add(Role("Auditor", HAND_ROLE));
        api["api"]!["oauth2PermissionScopes"]!.AsArray().Add(Role("Reports.Read", HAND_SCOPE));
        api["api"]!["preAuthorizedApplications"] = new JsonArray(new JsonObject { ["appId"] = HAND_ROLE });
        api["identifierUris"]!.AsArray().Add("api://hand-added");
        spa["spa"]!["redirectUris"]!.AsArray().Add(HAND_REDIRECT);
        spa["requiredResourceAccess"]!.AsArray().Add(Access("hand-added-resource", HAND_PERMISSION));
        Resource(spa, GRAPH_APP_ID)["resourceAccess"]!.AsArray().Add(Entry(HAND_PERMISSION));
        api["appRoles"]!.AsArray().Single(r => (string?)r!["value"] == "Client")!["allowedMemberTypes"] =
            new JsonArray("User", "Application");
        // And take something away that the script has to put back.
        RemoveWhere(api["appRoles"]!.AsArray(), r => (string?)r["value"] == "Advisor");
        spa["spa"]!["redirectUris"]!.AsArray().RemoveAt(0);

        var run = await Register(DEV, tenant);

        run.ExitCode.Should().Be(0, run.Output);
        tenant = ReadState();
        api = App(tenant, "rajfinancial-api-dev");
        spa = App(tenant, "rajfinancial-spa-dev");
        Values(api["appRoles"]!).Should().BeEquivalentTo("Client", "Administrator", "Advisor", "Auditor");
        Values(api["api"]!["oauth2PermissionScopes"]!).Should()
            .BeEquivalentTo("user_impersonation", "Accounts.Read", "Accounts.ReadWrite", "Reports.Read");
        api["api"]!["preAuthorizedApplications"]!.AsArray().Should().HaveCount(1);
        Strings(api["appRoles"]!.AsArray().Single(r => (string?)r!["value"] == "Client")!["allowedMemberTypes"]!)
            .Should().BeEquivalentTo("User", "Application");
        Strings(api["identifierUris"]!).Should().Contain(["api://hand-added", "api://rajfinancial-api-dev"]);
        Strings(spa["spa"]!["redirectUris"]!).Should().Contain(HAND_REDIRECT).And.HaveCount(4);
        Resource(spa, "hand-added-resource")["resourceAccess"]!.AsArray().Should().HaveCount(1);
        Resource(spa, GRAPH_APP_ID)["resourceAccess"]!.AsArray().Should().HaveCount(5);
        run.Output.Should().ContainAll("Auditor", "Reports.Read", HAND_REDIRECT, "hand-added-resource", HAND_PERMISSION);
    }

    [Fact]
    public async Task Nothing_to_change_makes_no_write_calls()
    {
        await Register(DEV, EmptyTenant(DEV), "-CreateRecordedApps");

        var run = await Register(DEV, ReadState());

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("appRoles", "value", "Advisor", "id", OTHER_ID)]
    [InlineData("appRoles", "value", "Advisor", "value", "Planner")]
    [InlineData("oauth2PermissionScopes", "value", "Accounts.Read", "id", OTHER_ID)]
    [InlineData("oauth2PermissionScopes", "value", "Accounts.Read", "value", "Books.Read")]
    public async Task Identifier_conflict_stops_before_any_write(
        string collection, string key, string match, string change, string replacement)
    {
        await Register(DEV, EmptyTenant(DEV), "-CreateRecordedApps");
        var tenant = ReadState();
        var api = App(tenant, "rajfinancial-api-dev");
        var entries = (collection == "appRoles" ? api[collection] : api["api"]![collection])!.AsArray();
        entries.Single(e => (string?)e![key] == match)![change] = replacement;
        // Something else is missing too: it must not be written either.
        RemoveWhere(App(tenant, "rajfinancial-spa-dev")["spa"]!["redirectUris"]!.AsArray(), _ => true);

        var run = await Register(DEV, tenant);

        run.ExitCode.Should().NotBe(0);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain(change == "value" ? replacement : match);
    }

    [Theory]
    [InlineData("^GET .*applications\\?")]
    [InlineData("^PATCH .*applications/")]
    [InlineData("^POST .*servicePrincipals")]
    [InlineData("^POST .*oauth2PermissionGrants")]
    [InlineData("^POST .*includeApplications")]
    public async Task Failing_call_ends_with_an_error(string failing)
    {
        var tenant = EmptyTenant(DEV);
        tenant["apps"] = new JsonArray(new JsonObject
        {
            ["id"] = "api-object", ["appId"] = SourceValue(DEV, "entraExternalIdClientId"),
            ["displayName"] = "rajfinancial-api-dev"
        });

        var run = await Register(DEV, tenant, "-CreateRecordedApps", failing);

        run.Calls.Should().Contain(call => Regex.IsMatch(call, failing));
        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Registration Complete");
    }

    [Fact]
    public async Task Change_that_does_not_read_back_ends_with_an_error()
    {
        await Register(DEV, EmptyTenant(DEV), "-CreateRecordedApps");
        var tenant = ReadState();
        RemoveWhere(App(tenant, "rajfinancial-spa-dev")["spa"]!["redirectUris"]!.AsArray(), _ => true);

        var run = await Register(DEV, tenant, "-VerifyDelaySeconds 0", ignore: "^PATCH ");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Registration Complete");
    }

    [Fact]
    public async Task Another_app_under_the_configured_name_stops_before_any_write()
    {
        var tenant = EmptyTenant(PROD);
        tenant["apps"] = new JsonArray(new JsonObject
        {
            ["id"] = "api-object", ["appId"] = OTHER_ID, ["displayName"] = "rajfinancial-api"
        });

        var run = await Register(PROD, tenant, "-Apply");

        run.ExitCode.Should().NotBe(0);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("-Apply -WhatIf")]
    public async Task Production_writes_nothing_without_the_apply_switch(string arguments)
    {
        var run = await Register(PROD, EmptyTenant(PROD), arguments + " -CreateRecordedApps");

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Calls.Should().NotContain(c => c.StartsWith("keyvault"));
        run.Output.Should().ContainAll("rajfinancial-api", "https://app.rajfinancial.net", "Advisor");
        File.Exists(Path.Combine(work, "scripts", "infra", "entra-config-prod.json")).Should().BeFalse();
    }

    [Fact]
    public async Task Production_writes_with_the_apply_switch()
    {
        var run = await Register(PROD, EmptyTenant(PROD), "-Apply -CreateRecordedApps");

        run.ExitCode.Should().Be(0, run.Output);
        Values(App(ReadState(), "rajfinancial-api")["appRoles"]!).Should().HaveCount(3);
    }

    [Theory]
    [InlineData(PROD, "", false, false)]
    [InlineData(PROD, "-ConfigureGitHubSignIn", false, true)]
    [InlineData(PROD, "-ApplyEntra", true, false)]
    [InlineData(DEV, "", false, true)]
    public async Task Deployment_script_defaults(string environment, string arguments, bool apply, bool gitHubSignIn)
    {
        var infra = Path.Combine(work, "scripts", "infra");
        var record = Path.Combine(work, "record.log");
        await File.WriteAllTextAsync(Path.Combine(infra, "register-entra-apps.ps1"),
            $"param($Environment, [switch]$Apply)\nAdd-Content '{record}' \"register apply=$Apply\"\n");
        await File.WriteAllTextAsync(Path.Combine(work, "scripts", "add-entra-federated-credentials.ps1"),
            $"param($Environment, $EntraTenantId, $AppClientId)\nAdd-Content '{record}' 'github'\n");
        await File.WriteAllTextAsync(Path.Combine(infra, $"entra-config-{environment}.json"),
            """{ "spa": { "appId": "spa" } }""");

        var run = await Run(EmptyTenant(environment),
            $"& '{Path.Combine(infra, "deploy-environment.ps1")}' -Environment {environment} -SkipInfra -SkipSqlAccess {arguments}");

        run.ExitCode.Should().Be(0, run.Output);
        var recorded = await File.ReadAllLinesAsync(record);
        recorded.Should().Contain($"register apply={apply}");
        recorded.Contains("github").Should().Be(gitHubSignIn);
    }

    [Theory]
    [InlineData("", "Entra app registrations: applied", "GitHub sign-in: set up", 0)]
    [InlineData("throw 'boom'", "Entra app registrations: applied", "GitHub sign-in: FAILED", 1)]
    [InlineData("exit 1", "Entra app registrations: applied", "GitHub sign-in: FAILED", 1)]
    public async Task Deployment_summary_reports_each_step(string gitHubScript, string entra, string gitHub, int exitCode)
    {
        var run = await DeployEntra(DEV, "", gitHubScript);

        run.ExitCode.Should().Be(exitCode, run.Output);
        run.Output.Should().ContainAll(entra, gitHub);
        run.Output.Contains("Deployment Complete").Should().Be(exitCode == 0);
    }

    [Theory]
    [InlineData(PROD, "", "Entra app registrations: dry run", "GitHub sign-in: off")]
    [InlineData(PROD, "-SkipEntra", "Entra app registrations: skipped", "GitHub sign-in: skipped")]
    public async Task Deployment_summary_reports_steps_that_did_not_run(
        string environment, string arguments, string entra, string gitHub)
    {
        var run = await DeployEntra(environment, arguments);

        run.ExitCode.Should().Be(0, run.Output);
        run.Output.Should().ContainAll(entra, gitHub);
    }

    [Fact]
    public async Task GitHub_sign_in_without_the_Entra_step_is_rejected()
    {
        var run = await DeployEntra(PROD, "-SkipEntra -ConfigureGitHubSignIn");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().BeEmpty();
    }

    /// <summary>Runs only the Entra steps of the deployment script, with both scripts it calls stubbed.</summary>
    private async Task<Result> DeployEntra(string environment, string arguments, string gitHubScript = "")
    {
        var infra = Path.Combine(work, "scripts", "infra");
        await File.WriteAllTextAsync(Path.Combine(infra, "register-entra-apps.ps1"),
            "param($Environment, [switch]$Apply)\n");
        await File.WriteAllTextAsync(Path.Combine(work, "scripts", "add-entra-federated-credentials.ps1"),
            $"param($Environment, $EntraTenantId, $AppClientId)\n{gitHubScript}\n");
        await File.WriteAllTextAsync(Path.Combine(infra, $"entra-config-{environment}.json"),
            """{ "spa": { "appId": "spa" } }""");

        return await Run(EmptyTenant(environment),
            $"& '{Path.Combine(infra, "deploy-environment.ps1")}' -Environment {environment} -SkipInfra -SkipSqlAccess {arguments}");
    }

    private sealed record Result(int ExitCode, string Output, string[] Calls)
    {
        /// <summary>Calls that change something in the tenant or the key vault.</summary>
        public IEnumerable<string> Writes =>
            Calls.Where(c => Regex.IsMatch(c,
                "^(POST|PATCH|PUT|DELETE) |^keyvault |^ad (sp create|app owner add|app permission|app federated-credential create)"));
    }

    private Task<Result> Register(string environment, JsonNode tenant, string arguments = "",
        string? failing = null, string? ignore = null, string? change = null) =>
        Run(tenant,
            $"& '{Path.Combine(work, "scripts", "infra", "register-entra-apps.ps1")}' -Environment {environment} " +
            arguments,
            failing, ignore, change);

    private async Task<Result> Run(JsonNode tenant, string command, string? failing = null, string? ignore = null,
        string? change = null)
    {
        await File.WriteAllTextAsync(StateFile, tenant.ToJsonString());
        await File.WriteAllTextAsync(LogFile, "");
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     $". '{Path.Combine(Root, "tests", "Architecture.Tests", "Scripts", "fake-az.ps1")}'; {command}"
                 })
            start.ArgumentList.Add(argument);
        start.Environment["FAKE_AZ_STATE"] = StateFile;
        start.Environment["FAKE_AZ_LOG"] = LogFile;
        start.Environment["FAKE_AZ_FAIL"] = failing ?? "";
        start.Environment["FAKE_AZ_IGNORE"] = ignore ?? "";
        start.Environment["FAKE_AZ_CHANGE"] = change ?? "";
        start.Environment["NO_COLOR"] = "1";
        var dev = (string?)tenant["tenantId"] == SourceValue(DEV, "entraExternalIdTenantId");
        start.Environment["FAKE_AZ_API_CLIENT_ID"] = SourceValue(dev ? DEV : PROD, "entraExternalIdClientId");

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);

        return new Result(process.ExitCode, output + await errors, await File.ReadAllLinesAsync(LogFile));
    }

    private JsonNode ReadState() => JsonNode.Parse(File.ReadAllText(StateFile))!;

    private static JsonNode EmptyTenant(string environment) => new JsonObject
    {
        ["tenantId"] = SourceValue(environment, "entraExternalIdTenantId"),
        ["apps"] = new JsonArray(),
        ["servicePrincipals"] = new JsonArray(new JsonObject
        {
            ["id"] = "graph-sp", ["appId"] = GRAPH_APP_ID,
            ["appRoles"] = new JsonArray(
                new JsonObject { ["id"] = OWNED_BY_ROLE, ["value"] = "Application.ReadWrite.OwnedBy" })
        }),
        ["flows"] = new JsonArray(new JsonObject { ["id"] = "flow", ["displayName"] = "SignUp_SignIn" }),
        ["linked"] = new JsonArray(),
        ["grants"] = new JsonArray(),
        ["assignments"] = new JsonArray()
    };

    private static JsonNode App(JsonNode tenant, string name) =>
        tenant["apps"]!.AsArray().Single(a => (string?)a!["displayName"] == name)!;

    private static JsonNode Resource(JsonNode app, string appId) =>
        app["requiredResourceAccess"]!.AsArray().Single(r => (string?)r!["resourceAppId"] == appId)!;

    private static JsonObject Role(string value, string id) => new()
    {
        ["id"] = id, ["value"] = value, ["displayName"] = value, ["isEnabled"] = true
    };

    private static JsonObject Entry(string id) => new() { ["id"] = id, ["type"] = "Scope" };

    private static JsonObject Access(string resource, string id) => new()
    {
        ["resourceAppId"] = resource, ["resourceAccess"] = new JsonArray(Entry(id))
    };

    private static void RemoveWhere(JsonArray array, Func<JsonNode, bool> match)
    {
        for (var index = array.Count - 1; index >= 0; index--)
        {
            if (match(array[index]!))
                array.RemoveAt(index);
        }
    }

    private static IEnumerable<string> Values(JsonNode entries) =>
        entries.AsArray().Select(e => (string)e!["value"]!);

    private static IEnumerable<string> Strings(JsonNode entries) => entries.AsArray().Select(e => (string)e!);

    private static string SourceValue(string environment, string name) =>
        Regex.Match(File.ReadAllText(Path.Combine(Root, "infra", "parameters", $"{environment}.bicepparam")),
            $"(?m)^param {name} = '([^']+)'").Groups[1].Value;

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "infra", "main.bicep")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }
}
