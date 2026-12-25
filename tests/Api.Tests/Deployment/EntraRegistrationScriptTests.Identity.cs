using System.Text.Json.Nodes;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Deployment;

/// <summary>Which app registration gets changed, and that it is still as planned when changed.</summary>
public sealed partial class EntraRegistrationScriptTests
{
    private const string API_NAME = "rajfinancial-api-dev";
    private const string SPA_NAME = "rajfinancial-spa-dev";

    [Theory]
    [InlineData(API_NAME)]
    [InlineData(SPA_NAME)]
    public async Task Renamed_app_is_found_by_its_recorded_id_and_not_duplicated(string name)
    {
        var tenant = await Registered();
        App(tenant, name)["displayName"] = "renamed by hand";
        RemoveWhere(App(tenant, "renamed by hand")["identifierUris"]?.AsArray() ?? [], _ => true);

        var run = await Register(DEV, tenant);

        run.ExitCode.Should().Be(0, run.Output);
        ReadState()["apps"]!.AsArray().Should().HaveCount(2);
    }

    [Theory]
    [InlineData(API_NAME, "")]
    [InlineData(SPA_NAME, "")]
    [InlineData(SPA_NAME, "-SpaClientId " + OTHER_ID)]
    public async Task Id_and_name_pointing_to_different_apps_stops_before_any_write(string name, string arguments)
    {
        var tenant = await Registered();
        var app = App(tenant, name);
        var other = new JsonObject { ["id"] = "other-object", ["appId"] = OTHER_ID, ["displayName"] = name };
        if (arguments.Length == 0)
            app["displayName"] = "renamed by hand";
        tenant["apps"]!.AsArray().Add(other);

        var run = await Register(DEV, tenant, arguments);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("-SpaClientId " + OTHER_ID)]
    public async Task Missing_recorded_app_is_created_only_on_request(string arguments)
    {
        var run = await Register(DEV, EmptyTenant(DEV), arguments);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("-CreateRecordedApps");
    }

    // No config file and no -SpaClientId: a name match alone must never be adopted.
    [Theory]
    [InlineData("-Apply")]
    [InlineData("-Apply -CreateRecordedApps")]
    public async Task App_found_only_by_name_is_never_taken_over(string arguments)
    {
        var tenant = EmptyTenant(PROD);
        tenant["apps"] = new JsonArray(
            new JsonObject
            {
                ["id"] = "api-object", ["appId"] = SourceValue(PROD, "entraExternalIdClientId"),
                ["displayName"] = "rajfinancial-api"
            },
            new JsonObject { ["id"] = "foreign-object", ["appId"] = OTHER_ID, ["displayName"] = "rajfinancial-spa" });

        var run = await Register(PROD, tenant, arguments);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("-SpaClientId").And.Contain(OTHER_ID);
    }

    [Fact]
    public async Task App_with_no_recorded_id_is_created_only_on_request()
    {
        var tenant = await Registered();
        RemoveWhere(tenant["apps"]!.AsArray(), a => (string?)a["displayName"] == SPA_NAME);
        File.Delete(Path.Join(work, "scripts", "infra", "entra-config-dev.json"));

        var run = await Register(DEV, tenant);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("-CreateRecordedApps");
    }

    [Fact]
    public async Task Plan_names_the_apps_it_matched()
    {
        var tenant = await Registered();

        var run = await Register(DEV, tenant);

        foreach (var name in new[] { API_NAME, SPA_NAME })
            run.Output.Should().Contain($"'{name}' ({(string)App(tenant, name)["appId"]!})");
    }

    [Fact]
    public async Task Admin_only_scope_is_not_opened_to_user_consent()
    {
        var tenant = await Registered();
        var scopes = App(tenant, API_NAME)["api"]!["oauth2PermissionScopes"]!.AsArray();
        scopes.Single(s => (string?)s!["value"] == "Accounts.Read")!["type"] = "Admin";

        var run = await Register(DEV, tenant);

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("Scope 'Accounts.Read' is type 'Admin' and stays so");
    }

    [Fact]
    public async Task Identifier_uri_held_by_another_app_stops_before_any_write()
    {
        var tenant = EmptyTenant(DEV);
        tenant["apps"] = new JsonArray(new JsonObject
        {
            ["id"] = "other-object", ["appId"] = OTHER_ID, ["displayName"] = "another app",
            ["identifierUris"] = new JsonArray("api://rajfinancial-api-dev")
        });

        var run = await Register(DEV, tenant, "-CreateRecordedApps");

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Change_made_after_planning_is_kept()
    {
        var tenant = await Registered();
        RemoveWhere(App(tenant, API_NAME)["appRoles"]!.AsArray(), r => (string?)r["value"] == "Advisor");

        var run = await Register(DEV, tenant, change: await OnApiRead("-not ($log -match '^PATCH')",
            "$app.appRoles = @($app.appRoles) + @{ id = '" + HAND_ROLE + "'; value = 'Auditor' }"));

        run.ExitCode.Should().Be(0, run.Output);
        Values(App(ReadState(), API_NAME)["appRoles"]!).Should()
            .BeEquivalentTo("Client", "Administrator", "Advisor", "Auditor");
    }

    [Fact]
    public async Task Conflict_appearing_after_planning_stops_the_change()
    {
        var tenant = await Registered();
        RemoveWhere(App(tenant, API_NAME)["appRoles"]!.AsArray(), r => (string?)r["value"] == "Advisor");

        var run = await Register(DEV, tenant, change: await OnApiRead("-not ($log -match '^PATCH')",
            "$app.appRoles = @($app.appRoles) + @{ id = '" + HAND_ROLE + "'; value = 'Advisor' }"));

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Calls.Should().NotContain(c => c.StartsWith("PATCH "));
    }

    [Fact]
    public async Task Entry_missing_after_the_change_ends_with_an_error()
    {
        var tenant = await Registered();
        var roles = App(tenant, API_NAME)["appRoles"]!.AsArray();
        roles.Add(Role("Auditor", HAND_ROLE));
        RemoveWhere(roles, r => (string?)r["value"] == "Advisor");

        var run = await Register(DEV, tenant, "-VerifyDelaySeconds 0", change: await OnApiRead("$log -match '^PATCH'",
            "$app.appRoles = @($app.appRoles | Where-Object { $_.value -ne 'Auditor' })"));

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().Contain(HAND_ROLE).And.NotContain("Registration Complete");
    }

    [Fact]
    public async Task Added_entry_read_back_with_another_identifier_ends_with_an_error()
    {
        var tenant = await Registered();
        RemoveWhere(App(tenant, API_NAME)["appRoles"]!.AsArray(), r => (string?)r["value"] == "Advisor");

        var run = await Register(DEV, tenant, "-VerifyDelaySeconds 0", change: await OnApiRead("$log -match '^PATCH'",
            "($app.appRoles | Where-Object { $_.value -eq 'Advisor' }).id = '" + HAND_ROLE + "'"));

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().Contain(HAND_ROLE).And.NotContain("Registration Complete");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("^PATCH .*oauth2PermissionGrants")]
    public async Task Consent_that_lacks_a_scope_is_completed_or_reported(string? ignored)
    {
        var tenant = await Registered();
        var grant = tenant["grants"]!.AsArray()
            .Single(g => ((string)g!["scope"]!).Contains("offline_access"))!;
        grant["scope"] = "openid Extra.Read";

        var run = await Register(DEV, tenant, "-VerifyDelaySeconds 0", ignore: ignored);

        if (ignored is null)
        {
            run.ExitCode.Should().Be(0, run.Output);
            var scopes = ReadState()["grants"]!.AsArray()
                .Single(g => (string?)g!["id"] == (string?)grant["id"])!["scope"]!.ToString().Split(' ');
            scopes.Should().BeEquivalentTo("openid", "profile", "email", "offline_access", "Extra.Read");
        }
        else
        {
            run.ExitCode.Should().NotBe(0, run.Output);
            run.Output.Should().NotContain("Registration Complete");
        }
    }

    private async Task<JsonNode> Registered()
    {
        var run = await Register(DEV, EmptyTenant(DEV), "-CreateRecordedApps");
        run.ExitCode.Should().Be(0, run.Output);
        return ReadState();
    }

    /// <summary>Has the fake change the API app just before it is read by ID.</summary>
    private async Task<string> OnApiRead(string condition, string change)
    {
        var script = Path.Join(work, "change.ps1");
        await File.WriteAllTextAsync(script,
            "param($state, $id, $log)\n" +
            "$app = $state.apps | Where-Object { $_.id -eq $id }\n" +
            $"if ($app.displayName -eq '{API_NAME}' -and ({condition})) {{ {change} }}\n");
        return script;
    }
}
