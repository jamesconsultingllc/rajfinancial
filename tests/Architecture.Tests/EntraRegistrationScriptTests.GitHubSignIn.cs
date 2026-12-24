using System.Text.Json.Nodes;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary><c>scripts/add-entra-federated-credentials.ps1</c>: what GitHub Actions may sign in as.</summary>
public sealed partial class EntraRegistrationScriptTests
{
    private const string OWNED_BY_ROLE = "aaaaaaaa-0000-0000-0000-00000000000a";
    private const string SPA_APP_ID = "spa-app";
    private const string ISSUER = "https://token.actions.githubusercontent.com";
    private const string SUBJECT = "repo:jamesconsultingllc/rajfinancial:environment:";

    [Theory]
    [InlineData(DEV, "preview")]
    [InlineData(PROD, "production")]
    public async Task Sign_in_setup_grants_only_what_the_environment_needs(string environment, string gitHubEnvironment)
    {
        var run = await SignIn(environment, TenantWithSpa(environment));

        run.ExitCode.Should().Be(0, run.Output);
        var tenant = ReadState();
        var app = App(tenant, "spa");
        app["federatedCredentials"]!.AsArray().Select(c => (string)c!["subject"]!)
            .Should().Equal(SUBJECT + gitHubEnvironment);
        Strings(app["owners"]!).Should().Equal("sp-" + SPA_APP_ID);
        tenant["assignments"]!.AsArray().Select(a => (string)a!["appRoleId"]!).Should().Equal(OWNED_BY_ROLE);
        run.Calls.Should().NotContain(c => c.Contains("admin-consent"));

        var again = await SignIn(environment, ReadState());

        again.ExitCode.Should().Be(0, again.Output);
        again.Writes.Should().BeEmpty();
    }

    /// <summary>A declared permission is not a granted one: the assignment is what counts.</summary>
    [Fact]
    public async Task Declared_but_unassigned_permission_is_assigned()
    {
        await SignIn(DEV, TenantWithSpa(DEV));
        var tenant = ReadState();
        tenant["assignments"] = new JsonArray();

        var run = await SignIn(DEV, tenant);

        run.ExitCode.Should().Be(0, run.Output);
        ReadState()["assignments"]!.AsArray().Should().HaveCount(1);
    }

    [Theory]
    [InlineData("github-oidc-preview", SUBJECT + "other", ISSUER)]
    [InlineData("github-oidc-preview", SUBJECT + "preview", "https://issuer.example")]
    [InlineData("another-name", SUBJECT + "preview", ISSUER)]
    public async Task Different_existing_credential_stops_before_any_write(string name, string subject, string issuer)
    {
        var tenant = TenantWithSpa(DEV);
        App(tenant, "spa")["federatedCredentials"] = new JsonArray(new JsonObject
        {
            ["name"] = name, ["subject"] = subject, ["issuer"] = issuer,
            ["audiences"] = new JsonArray("api://AzureADTokenExchange")
        });

        var run = await SignIn(DEV, tenant);

        run.ExitCode.Should().NotBe(0);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("^login")]
    [InlineData("^ad app show")]
    [InlineData("^ad sp list")]
    [InlineData("^ad sp create")]
    [InlineData("^ad app owner list")]
    [InlineData("^ad app owner add")]
    [InlineData("^ad app permission add")]
    [InlineData("^GET .*appRoleAssignments")]
    [InlineData("^POST .*appRoleAssignments")]
    [InlineData("^ad app federated-credential list")]
    [InlineData("^ad app federated-credential create")]
    public async Task Failing_sign_in_call_ends_with_an_error(string failing)
    {
        var run = await SignIn(DEV, TenantWithSpa(DEV), failing);

        run.Calls[^1].Should().MatchRegex(failing);
        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Setup complete");
    }

    [Theory]
    [InlineData("^ad app owner add")]
    [InlineData("^POST .*appRoleAssignments")]
    [InlineData("^ad app federated-credential create")]
    public async Task Sign_in_change_that_does_not_read_back_ends_with_an_error(string ignored)
    {
        var run = await SignIn(DEV, TenantWithSpa(DEV), ignore: ignored);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Setup complete");
    }

    private static JsonNode TenantWithSpa(string environment)
    {
        var tenant = EmptyTenant(environment);
        tenant["apps"] = new JsonArray(new JsonObject
        {
            ["id"] = "spa-object", ["appId"] = SPA_APP_ID, ["displayName"] = "spa"
        });
        return tenant;
    }

    private Task<Result> SignIn(string environment, JsonNode tenant, string? failing = null, string? ignore = null) =>
        Run(tenant,
            $"& '{Path.Combine(work, "scripts", "add-entra-federated-credentials.ps1")}' -Environment {environment} " +
            $"-EntraTenantId {SourceValue(environment, "entraExternalIdTenantId")} -AppClientId {SPA_APP_ID} " +
            "-VerifyDelaySeconds 0",
            failing, ignore);
}
