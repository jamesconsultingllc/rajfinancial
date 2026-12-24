using System.Text.Json.Nodes;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary><c>scripts/infra/reset-test-user-passwords.ps1</c>.</summary>
public sealed partial class EntraRegistrationScriptTests
{
    [Fact]
    public async Task Production_reset_only_lists_without_the_apply_switch()
    {
        var run = await ResetPasswords(PROD, "", TenantWithTestUsers(PROD));

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("test-client@").And.NotContain("test-admin@");
    }

    [Theory]
    [InlineData(PROD, "-Apply", new[] { "test-client", "test-advisor" })]
    [InlineData(DEV, "", new[] { "test-client", "test-admin", "test-advisor" })]
    public async Task Reset_stores_the_new_passwords_without_showing_them(
        string environment, string arguments, string[] reset)
    {
        var run = await ResetPasswords(environment, $"{arguments} {VAULT_ARGUMENTS}", TenantWithTestUsers(environment));

        run.ExitCode.Should().Be(0, run.Output);
        var tenant = ReadState();
        var changed = tenant["users"]!.AsArray().Where(u => u!["passwordProfile"] is not null).ToArray();
        changed.Select(u => (string)u!["mailNickname"]!).Should().BeEquivalentTo(reset);
        var passwords = changed.Select(u => (string)u!["passwordProfile"]!["password"]!).ToArray();
        tenant["secrets"]!.AsObject().Select(s => (string)s.Value!).Should().BeEquivalentTo(passwords);
        foreach (var password in passwords)
        {
            run.Output.Should().NotContain(password);
            run.Calls.Should().NotContain(c => c.Contains(password));
        }

        AssertFilesProtectedAndRemoved(run);
    }

    [Theory]
    [InlineData(PROD, "-Apply")]
    [InlineData(DEV, "")]
    [InlineData(DEV, "-SkipKeyVault")]
    [InlineData(PROD, "-Apply " + VAULT_ARGUMENTS + " -AdminPassword (ConvertTo-SecureString x -AsPlainText -Force)")]
    public async Task Incomplete_or_unsafe_reset_stops_before_any_write(string environment, string arguments)
    {
        var run = await ResetPasswords(environment, arguments, TenantWithTestUsers(environment));

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Missing_user_stops_before_any_write()
    {
        var tenant = TenantWithTestUsers(DEV);
        RemoveWhere(tenant["users"]!.AsArray(), u => (string?)u["mailNickname"] == "test-advisor");

        var run = await ResetPasswords(DEV, VAULT_ARGUMENTS, tenant);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("^keyvault secret set")]
    [InlineData("^PATCH .*/users/")]
    [InlineData("^GET .*/users/")]
    public async Task Failing_reset_call_ends_with_an_error(string failing)
    {
        var run = await ResetPasswords(DEV, VAULT_ARGUMENTS, TenantWithTestUsers(DEV), failing);

        run.Calls[^1].Should().MatchRegex(failing);
        run.ExitCode.Should().NotBe(0, run.Output);
        AssertFilesProtectedAndRemoved(run);
    }

    private static JsonNode TenantWithTestUsers(string environment)
    {
        var tenant = EmptyTenant(environment);
        tenant["servicePrincipals"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "api-sp", ["appId"] = SourceValue(environment, "entraExternalIdClientId")
        });
        foreach (var collection in new[] { "groups", "members", "policies" })
            tenant[collection] = new JsonArray();
        tenant["secrets"] = new JsonObject();
        tenant["users"] = new JsonArray(new[] { "test-client", "test-admin", "test-advisor" }
            .Select(name => (JsonNode)new JsonObject
            {
                ["id"] = "user-" + name, ["mailNickname"] = name,
                ["userPrincipalName"] = $"{name}@rajfinancial{environment}.onmicrosoft.com"
            }).ToArray());
        return tenant;
    }

    private Task<Result> ResetPasswords(string environment, string arguments, JsonNode tenant, string? failing = null) =>
        Run(tenant,
            $"& '{Path.Combine(work, "scripts", "infra", "reset-test-user-passwords.ps1")}' " +
            $"-Environment {environment} {arguments}",
            failing);
}
